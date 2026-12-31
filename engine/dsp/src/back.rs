//! Levelling and limiter, in the callback. A new stage is built outside of it and handed over without a lock.

use crate::{LEVEL, LIMIT, MAX_CHANNELS};
use sonora::config::{FixedDigital, GainController2, MaxProcessingRate, Pipeline};
use sonora::{AudioProcessing, Config, StreamConfig};
use std::array::from_fn;
use std::ptr::null_mut;
use std::sync::Arc;
use std::sync::atomic::{AtomicPtr, Ordering::*};

/// The loudness every voice is brought to, in dBFS. A normal voice recording has -16 to -19; the limiter holds the peaks.
const TARGET_DB: f32 = -16.5;
const MAX_GAIN_DB: f32 = 40.0;
/// Quieter frames are never a voice.
const SILENCE_DB: f32 = -60.0;
/// A voice stands out this far from the background noise.
const ABOVE_NOISE_DB: f32 = 8.0;
/// Background noise is not raised above this.
const MAX_NOISE_DB: f32 = -40.0;
/// Single frames may be this much louder than the voice as a whole.
const PEAK_DB: f32 = 10.0;
/// Frames of 10 ms: the voice is measured over the last 0.4 s of speech, the noise is the quietest frame of 1.5 to 3 s.
const VOICE_FRAMES: usize = 40;
const NOISE_FRAMES: usize = 150;

/// Finds the gain that brings the voice to `TARGET_DB`. Forgets quickly, so a whisper after a scream is raised at once.
/// It holds the gain in pauses, so that they do not fill with noise.
struct Leveller {
    voice: [f32; VOICE_FRAMES],
    heard: usize,
    noise: [f32; 2],
    frames: usize,
    gain_db: f32,
}

impl Leveller {
    fn new() -> Self {
        Self { voice: [0.0; VOICE_FRAMES], heard: 0, noise: [f32::INFINITY; 2], frames: 0, gain_db: 0.0 }
    }

    /// `power` is the mean square of the next frame. Returns the gain in dB for its end.
    fn next(&mut self, power: f32) -> f32 {
        // Digital silence, such as a muted microphone, says nothing about the noise.
        if power < 1e-14 {
            return self.gain_db;
        }
        let level = 10.0 * power.log10();
        if self.frames == NOISE_FRAMES {
            self.noise = [self.noise[1], f32::INFINITY];
            self.frames = 0;
        }
        self.frames += 1;
        self.noise[1] = self.noise[1].min(level);
        let noise = self.noise[0].min(self.noise[1]);
        if level > SILENCE_DB && level > noise + ABOVE_NOISE_DB {
            self.voice[self.heard % VOICE_FRAMES] = power;
            self.heard += 1;
            let known = self.heard.min(VOICE_FRAMES);
            let voice = 10.0 * (self.voice[..known].iter().sum::<f32>() / known as f32).log10();
            let most = (MAX_NOISE_DB - noise).clamp(0.0, MAX_GAIN_DB);
            let wanted = (TARGET_DB - voice).min(most);
            // Down within 0.05 s, up within 0.5 s, so that the gaps between words are not pumped up.
            self.gain_db += (wanted - self.gain_db) * if wanted < self.gain_db { 0.2 } else { 0.02 };
        }
        // The start of a scream is turned down in the same frame.
        self.gain_db = self.gain_db.min((TARGET_DB + PEAK_DB - level).max(-MAX_GAIN_DB));
        self.gain_db
    }
}

pub struct Back {
    leveller: Option<Leveller>,
    /// Only the limiter.
    apm: AudioProcessing,
    input: Vec<Vec<f32>>,
    output: Vec<Vec<f32>>,
    fill: usize,
    /// Whole 10 ms frames need no buffering. Once a block of another size arrives, one frame of delay is added for good.
    direct: bool,
    /// The next frame is the first after silence and fades in.
    fresh: bool,
}

impl Back {
    fn new(rate: usize, channels: usize, level: bool) -> Self {
        let config = Config {
            pipeline: Pipeline { maximum_internal_processing_rate: MaxProcessingRate::Rate48kHz, ..Default::default() },
            gain_controller2: Some(GainController2 {
                fixed_digital: FixedDigital { gain_db: 0.0 },
                ..Default::default()
            }),
            ..Default::default()
        };
        let stream = StreamConfig::new(rate as u32, channels as u16);
        let buffers = || vec![vec![0.0; rate / 100]; channels];
        let mut back = Self {
            leveller: level.then(Leveller::new),
            apm: AudioProcessing::builder().config(config).capture_config(stream).build(),
            input: buffers(),
            output: buffers(),
            fill: 0,
            direct: true,
            fresh: false,
        };
        // Whatever it allocates on first use is allocated here.
        (0..20).for_each(|_| back.frame());
        back.fresh = true;
        back
    }

    fn frame(&mut self) {
        let channels = self.input.len();
        if let Some(leveller) = &mut self.leveller {
            let power = |x: &Vec<f32>| x.iter().map(|x| x * x).sum::<f32>() / x.len() as f32;
            let loudest = self.input.iter().map(power).fold(0.0, f32::max);
            let factor = |db: f32| 10f32.powf(db / 20.0);
            let from = factor(leveller.gain_db);
            let step = (factor(leveller.next(loudest)) - from) / self.input[0].len() as f32;
            for sound in &mut self.input {
                sound.iter_mut().enumerate().for_each(|(i, x)| *x *= from + step * (i + 1) as f32);
            }
        }
        let input: [&[f32]; MAX_CHANNELS] = from_fn(|c| self.input.get(c).map_or(&[][..], |x| x));
        let mut output = self.output.iter_mut();
        let mut output: [&mut [f32]; MAX_CHANNELS] = from_fn(|_| output.next().map_or(&mut [][..], |x| x));
        self.apm.process_capture_f32(&input[..channels], &mut output[..channels]).unwrap();
        if std::mem::take(&mut self.fresh) {
            for sound in &mut output[..channels] {
                let len = sound.len() as f32;
                sound.iter_mut().enumerate().for_each(|(i, x)| *x *= i as f32 / len);
            }
        }
    }

    fn process(&mut self, sound: &mut [f32]) {
        let (channels, len) = (self.input.len(), self.input[0].len());
        if self.direct && sound.len() % (channels * len) != 0 {
            self.direct = false;
            self.fresh = true;
            self.output.iter_mut().for_each(|x| x.fill(0.0));
        }
        if self.direct {
            for block in sound.chunks_exact_mut(channels * len) {
                for (i, x) in block.chunks_exact(channels).enumerate() {
                    (0..channels).for_each(|c| self.input[c][i] = x[c]);
                }
                self.frame();
                for (i, x) in block.chunks_exact_mut(channels).enumerate() {
                    (0..channels).for_each(|c| x[c] = self.output[c][i]);
                }
            }
            return;
        }
        for x in sound.chunks_exact_mut(channels) {
            for c in 0..channels {
                self.input[c][self.fill] = x[c];
                x[c] = self.output[c][self.fill];
            }
            self.fill += 1;
            if self.fill == len {
                self.fill = 0;
                self.frame();
            }
        }
    }
}

struct Node {
    /// None passes the sound through.
    back: Option<Back>,
    next: *mut Node,
}

#[derive(Default)]
struct Slots {
    new: AtomicPtr<Node>,
    /// A list, because the callback must not free anything.
    old: AtomicPtr<Node>,
}

impl Slots {
    fn free_old(&self) {
        let mut node = self.old.swap(null_mut(), Acquire);
        while !node.is_null() {
            node = unsafe { Box::from_raw(node) }.next;
        }
    }
}

impl Drop for Slots {
    fn drop(&mut self) {
        self.free_old();
        let new = *self.new.get_mut();
        if !new.is_null() {
            drop(unsafe { Box::from_raw(new) });
        }
    }
}

/// The side of the callback.
pub struct Level {
    slots: Arc<Slots>,
    current: *mut Node,
    changes: u64,
}

impl Level {
    /// Returns a number that changes whenever the sound may jump.
    pub fn process(&mut self, sound: &mut [f32], channels: usize) -> u64 {
        debug_assert!(sound.len() % channels == 0);
        let new = self.slots.new.swap(null_mut(), Acquire);
        if !new.is_null() {
            let old = std::mem::replace(&mut self.current, new);
            self.changes += 1;
            if !old.is_null() {
                let mut head = self.slots.old.load(Relaxed);
                loop {
                    unsafe { (*old).next = head };
                    match self.slots.old.compare_exchange_weak(head, old, Release, Relaxed) {
                        Ok(_) => break,
                        Err(now) => head = now,
                    }
                }
            }
        }
        let back = unsafe { self.current.as_mut() }.and_then(|node| node.back.as_mut());
        let Some(back) = back else { return self.changes * 2 };
        back.process(sound);
        self.changes * 2 + u64::from(!back.direct)
    }
}

impl Drop for Level {
    fn drop(&mut self) {
        if !self.current.is_null() {
            drop(unsafe { Box::from_raw(self.current) });
        }
    }
}

/// The side of the thread that reads the settings.
pub struct Control {
    slots: Arc<Slots>,
    rate: usize,
    channels: usize,
    settings: u32,
}

impl Control {
    pub fn configure(&mut self, settings: u32) {
        self.slots.free_old();
        let settings = settings & (LEVEL | LIMIT);
        // Kept when nothing changed, so that switching profiles does not reset the learned level.
        if settings == self.settings {
            return;
        }
        let back = (settings != 0).then(|| Back::new(self.rate, self.channels, settings & LEVEL != 0));
        let unused = self.slots.new.swap(Box::into_raw(Box::new(Node { back, next: null_mut() })), AcqRel);
        if !unused.is_null() {
            drop(unsafe { Box::from_raw(unused) });
        }
        self.settings = settings;
    }
}

pub fn pair(rate: usize, channels: usize) -> (Level, Control) {
    let slots = Arc::new(Slots::default());
    let level = Level { slots: slots.clone(), current: null_mut(), changes: 0 };
    (level, Control { slots, rate, channels, settings: 0 })
}
