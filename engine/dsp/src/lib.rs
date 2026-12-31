//! The microphone chain of monoeq. `front` runs before the profile's EQ: high-pass, echo cancelling, noise reduction.
//! `back` runs after it: levelling, limiter. Both are called by the audio engine on its real-time thread, so they never
//! allocate, lock or wait. The heavy part of `front` runs on a worker thread that has 10 or 20 ms per block. When a block is
//! late, or while a noise model is still loading, the callback plays the unprocessed sound with the same delay instead.

mod back;
mod reference;
mod worker;

use std::panic::{AssertUnwindSafe, catch_unwind};
use std::ptr::null_mut;
use std::slice::{from_raw_parts, from_raw_parts_mut};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering::*};

use back::Level;
use worker::Worker;

pub const MAX_CHANNELS: usize = 8;
/// More samples than any block plus all delays, at every rate. A power of two.
const RING: usize = 1 << 16;
const MAX_BLOCK: usize = 1 << 14;

// The settings, as passed by the engine.
pub const NOISE_LIGHT: u32 = 1;
pub const NOISE_FULL: u32 = 2;
pub const ECHO: u32 = 4;
pub const LEVEL: u32 = 8;
/// Set whenever a microphone profile is active. Without it the sound is not touched at all.
pub const LIMIT: u32 = 16;
const FRONT: u32 = NOISE_LIGHT | NOISE_FULL | ECHO;

fn ring() -> Box<[AtomicU32]> {
    (0..RING).map(|_| AtomicU32::new(0)).collect()
}
fn get(ring: &[AtomicU32], pos: u64) -> f32 {
    f32::from_bits(ring[pos as usize % RING].load(Relaxed))
}
fn set(ring: &[AtomicU32], pos: u64, value: f32) {
    ring[pos as usize % RING].store(value.to_bits(), Relaxed);
}

/// What the callback and the worker share. Positions count samples since the start and never go back.
struct Shared {
    rate: usize,
    input: Box<[AtomicU32]>,
    pushed: AtomicU64,
    /// The processed sound. Only `from..done` is valid.
    output: Box<[AtomicU32]>,
    from: AtomicU64,
    done: AtomicU64,
    /// How many samples the processing itself delays the sound.
    delay: AtomicU64,
    settings: AtomicU32,
    quit: AtomicBool,
    #[cfg(test)]
    stall_ms: AtomicU32,
    #[cfg(test)]
    explode: AtomicBool,
}

/// Hides the jump when the source of the sound changes: the difference at that point fades out within milliseconds.
struct Declick {
    source: u64,
    decay: f32,
    last: [f32; MAX_CHANNELS],
    offset: [f32; MAX_CHANNELS],
}

impl Declick {
    fn new(rate: usize) -> Self {
        Self { source: 0, decay: (-1.0 / (0.002 * rate as f32)).exp(), last: [0.0; MAX_CHANNELS], offset: [0.0; MAX_CHANNELS] }
    }

    fn run(&mut self, source: u64, sound: &mut [f32], channels: usize) {
        for c in 0..channels {
            if source != self.source {
                self.offset[c] = self.last[c] - sound[c];
            } else if self.offset[c].abs() < 1e-6 {
                self.offset[c] = 0.0;
            }
            if self.offset[c] != 0.0 {
                for x in sound[c..].iter_mut().step_by(channels) {
                    *x += self.offset[c];
                    self.offset[c] *= self.decay;
                }
            }
            self.last[c] = sound[sound.len() - channels + c];
        }
        self.source = source;
    }
}

/// Owned by the real-time thread.
struct Callback {
    shared: Arc<Shared>,
    worker: std::thread::Thread,
    inputs: usize,
    outputs: usize,
    /// What the block size needs, without the extra time for the full model.
    least: u64,
    lag: u64,
    front: Declick,
    back: Declick,
    level: Level,
    broken: bool,
    /// Blocks played while the front was on, and how many of them came too late after it had started.
    blocks: u64,
    late: u64,
    started: bool,
}

fn gcd(a: u64, b: u64) -> u64 {
    if b == 0 { a } else { gcd(b, a % b) }
}

impl Callback {
    fn front(&mut self, sound: &mut [f32]) {
        let (s, channels) = (&*self.shared, self.inputs);
        let n = (sound.len() / channels) as u64;
        let pos = s.pushed.load(Relaxed);
        for (i, frame) in sound.chunks_exact(channels).enumerate() {
            set(&s.input, pos + i as u64, frame.iter().sum::<f32>() / channels as f32);
        }
        s.pushed.store(pos + n, Release);
        let settings = s.settings.load(Relaxed);
        if settings & FRONT == 0 {
            self.started = false;
            return self.front.run(0, sound, channels);
        }
        self.worker.unpark();

        // Enough that the worker always has 10 ms, whatever the block size. The full model gets 20 ms, because on a busy PC
        // it takes up to 7 ms on average and single blocks take longer.
        let frame = (s.rate / 100) as u64;
        self.least = self.least.max(2 * frame + n - 2 * gcd(n, frame));
        self.lag = self.least + if settings & NOISE_FULL != 0 { frame } else { 0 };
        // `done` first: whatever belongs to it was stored before it.
        let done = s.done.load(Acquire);
        let (from, delay) = (s.from.load(Acquire), s.delay.load(Acquire));
        let start = pos.checked_sub(self.lag);
        let ready = start.is_some_and(|start| start >= from && start + n <= done);
        for (i, out) in sound.chunks_exact_mut(channels).enumerate() {
            let at = pos + i as u64;
            out.fill(match ready {
                true => get(&s.output, at - self.lag),
                false => at.checked_sub(self.lag + delay).map_or(0.0, |at| get(&s.input, at)),
            });
        }
        self.blocks += 1;
        self.late += u64::from(self.started && !ready);
        self.started |= ready;
        self.front.run((self.lag + delay) * 2 + u64::from(ready), sound, channels);
    }

    fn back(&mut self, sound: &mut [f32]) {
        let source = self.level.process(sound, self.outputs);
        self.back.run(source, sound, self.outputs);
    }
}

pub struct Mic {
    callback: Callback,
    worker: Option<Worker>,
    control: back::Control,
}

impl Mic {
    /// None for rates without whole 10 ms frames and for more than eight channels.
    fn new(rate: usize, inputs: usize, outputs: usize) -> Option<Self> {
        let channels = 1..=MAX_CHANNELS;
        if !(8000..=384_000).contains(&rate) || rate % 100 != 0 || !channels.contains(&inputs) || !channels.contains(&outputs) {
            return None;
        }
        let shared = Arc::new(Shared {
            rate,
            input: ring(),
            pushed: AtomicU64::new(0),
            output: ring(),
            from: AtomicU64::new(0),
            done: AtomicU64::new(0),
            delay: AtomicU64::new(0),
            settings: AtomicU32::new(0),
            quit: AtomicBool::new(false),
            #[cfg(test)]
            stall_ms: AtomicU32::new(0),
            #[cfg(test)]
            explode: AtomicBool::new(false),
        });
        let worker = Worker::start(shared.clone())?;
        let (level, control) = back::pair(rate, outputs);
        let callback = Callback {
            shared,
            worker: worker.thread(),
            inputs,
            outputs,
            least: 0,
            lag: 0,
            front: Declick::new(rate),
            back: Declick::new(rate),
            level,
            broken: false,
            blocks: 0,
            late: 0,
            started: false,
        };
        Some(Self { callback, worker: Some(worker), control })
    }
}

impl Drop for Mic {
    fn drop(&mut self) {
        self.callback.shared.quit.store(true, Release);
        drop(self.worker.take()); // waits for the block in progress
    }
}

/// Runs one stage in the callback. After a panic the sound passes through for good.
///
/// # Safety
/// `mic` is null or from `monoeq_mic_new`, `sound` holds `frames` interleaved frames, and only one thread calls this.
unsafe fn stage(mic: *mut Mic, sound: *mut f32, frames: usize, channels: fn(&Callback) -> usize, run: fn(&mut Callback, &mut [f32])) {
    if mic.is_null() || frames == 0 || frames > MAX_BLOCK {
        return;
    }
    // Only this field, because monoeq_mic_configure may be using the others.
    let callback = unsafe { &mut *(&raw mut (*mic).callback) };
    if callback.broken {
        return;
    }
    let sound = unsafe { from_raw_parts_mut(sound, frames * channels(callback)) };
    // A NaN or infinity would stay in every filter behind this.
    sound.iter_mut().filter(|x| !x.is_finite()).for_each(|x| *x = 0.0);
    if catch_unwind(AssertUnwindSafe(|| run(callback, sound))).is_err() {
        callback.broken = true;
    }
}

/// Returns null when this format cannot be processed. All functions accept that null and then do nothing.
#[unsafe(no_mangle)]
pub extern "C" fn monoeq_mic_new(rate: u32, inputs: u32, outputs: u32) -> *mut Mic {
    let mic = catch_unwind(|| Mic::new(rate as usize, inputs as usize, outputs as usize));
    mic.ok().flatten().map_or(null_mut(), |mic| Box::into_raw(Box::new(mic)))
}

/// # Safety
/// `mic` is null or from `monoeq_mic_new`, and is not used any more.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_mic_free(mic: *mut Mic) {
    if !mic.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { Box::from_raw(mic) })));
    }
}

/// Changes the settings while sound may be playing. Allocates, so never call it from the callback.
///
/// # Safety
/// `mic` is null or from `monoeq_mic_new`, and only one thread at a time calls this.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_mic_configure(mic: *mut Mic, settings: u32) {
    if mic.is_null() {
        return;
    }
    let control = unsafe { &mut *(&raw mut (*mic).control) };
    let shared = unsafe { &*(&raw const (*mic).callback.shared) };
    let _ = catch_unwind(AssertUnwindSafe(|| {
        control.configure(settings);
        shared.settings.store(settings, Release);
    }));
}

/// # Safety
/// See `stage`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_mic_front(mic: *mut Mic, sound: *mut f32, frames: u32) {
    unsafe { stage(mic, sound, frames as usize, |c| c.inputs, Callback::front) }
}

/// # Safety
/// See `stage`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_mic_back(mic: *mut Mic, sound: *mut f32, frames: u32) {
    unsafe { stage(mic, sound, frames as usize, |c| c.outputs, Callback::back) }
}

/// Blocks played so far with the front on, how many came too late, and how many seconds of reference the echo canceller got.
///
/// # Safety
/// `mic` is null or from `monoeq_mic_new`, and no callback is running. `out` has room for three numbers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_mic_statistics(mic: *const Mic, out: *mut u64) {
    let values = if mic.is_null() { [0; 3] } else { unsafe { [(*mic).callback.blocks, (*mic).callback.late, worker::referenced()] } };
    unsafe { from_raw_parts_mut(out, 3) }.copy_from_slice(&values);
}

/// One headset stream that may serve as the echo reference.
#[unsafe(no_mangle)]
pub extern "C" fn monoeq_reference_new() -> *mut reference::Tap {
    Box::into_raw(Box::new(reference::Tap::new()))
}

/// # Safety
/// `tap` is null or from `monoeq_reference_new`, and is not used any more.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_reference_free(tap: *mut reference::Tap) {
    if !tap.is_null() {
        drop(unsafe { Box::from_raw(tap) });
    }
}

/// Offers what the headset plays. Safe for the callback: a short loop over atomics.
///
/// # Safety
/// `tap` is null or from `monoeq_reference_new`, `sound` holds `frames` interleaved frames, one thread calls this.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monoeq_reference_write(tap: *mut reference::Tap, sound: *const f32, frames: u32, channels: u32, rate: u32) {
    if tap.is_null() || channels == 0 || frames as usize > MAX_BLOCK {
        return;
    }
    let sound = unsafe { from_raw_parts(sound, frames as usize * channels as usize) };
    unsafe { &mut *tap }.write(sound, channels as usize, rate);
}

#[cfg(test)]
mod tests;
