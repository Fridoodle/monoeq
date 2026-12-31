//! What the headset plays, handed from its engine instance to the ones of the microphone. All run in one process.

use crate::{RING, get, set};
use std::sync::atomic::{AtomicU32, AtomicU64, Ordering::*};

static SOUND: [AtomicU32; RING] = [const { AtomicU32::new(0) }; RING];
static WRITTEN: AtomicU64 = AtomicU64::new(0);
static RATE: AtomicU32 = AtomicU32::new(0);
/// The id of the tap that may write, or 0.
static OWNER: AtomicU64 = AtomicU64::new(0);

pub struct Tap {
    id: u64,
    seen: u64,
    waited: u32,
}

impl Tap {
    pub fn new() -> Self {
        static NEXT: AtomicU64 = AtomicU64::new(1);
        Self { id: NEXT.fetch_add(1, Relaxed), seen: 0, waited: 0 }
    }

    /// Claims the reference with the first sound, not on creation, because Windows also creates instances that never play.
    pub fn write(&mut self, sound: &[f32], channels: usize, rate: u32) {
        let owner = OWNER.load(Relaxed);
        let written = WRITTEN.load(Relaxed);
        if owner != self.id {
            // Another stream is the reference. Take over once it has written nothing for about a second.
            self.waited = if self.seen == written { self.waited + 1 } else { 0 };
            self.seen = written;
            if owner != 0 && self.waited < 100 || OWNER.compare_exchange(owner, self.id, Relaxed, Relaxed).is_err() {
                return;
            }
        }
        RATE.store(rate, Relaxed);
        for (i, frame) in sound.chunks_exact(channels).enumerate() {
            set(&SOUND, written + i as u64, frame.iter().sum::<f32>() / channels as f32);
        }
        WRITTEN.store(written + (sound.len() / channels) as u64, Release);
    }
}

impl Drop for Tap {
    fn drop(&mut self) {
        let _ = OWNER.compare_exchange(self.id, 0, Relaxed, Relaxed);
    }
}

/// Reads the reference in 10 ms frames, in step with the frames of one microphone.
#[derive(Default)]
pub struct Reader {
    pos: u64,
    rate: u32,
    seen: u64,
    quiet: u32,
}

impl Reader {
    /// Calls `feed` with a rate and a frame: usually once, but not at all or twice when the clocks of the devices differ.
    /// Returns whether the headset is playing. When it is not, the frame is silent.
    pub fn read(&mut self, mut feed: impl FnMut(u32, &[f32])) -> bool {
        let mut frame = [0.0; 3840];
        let (written, rate) = (WRITTEN.load(Acquire), RATE.load(Relaxed));
        self.quiet = if written == self.seen { self.quiet + 1 } else { 0 };
        self.seen = written;
        let len = rate as usize / 100;
        if self.quiet > 5 || rate % 100 != 0 || !(80..=frame.len()).contains(&len) {
            self.pos = written;
            feed(48_000, &frame[..480]);
            return false;
        }
        if rate != self.rate || written - self.pos > 20 * len as u64 {
            self.rate = rate;
            self.pos = written.saturating_sub(len as u64);
        }
        while written - self.pos >= len as u64 {
            for (i, x) in frame[..len].iter_mut().enumerate() {
                *x = get(&SOUND, self.pos + i as u64);
            }
            feed(rate, &frame[..len]);
            self.pos += len as u64;
        }
        true
    }
}
