//! Levelling and limiter, in the callback. A new stage is built outside of it and handed over without a lock.

use crate::{LEVEL, LIMIT, MAX_CHANNELS};
use sonora::config::{AdaptiveDigital, CaptureLevelAdjustment, FixedDigital, GainController2, MaxProcessingRate, Pipeline};
use sonora::{AudioProcessing, Config, StreamConfig};
use std::array::from_fn;
use std::ptr::null_mut;
use std::sync::Arc;
use std::sync::atomic::{AtomicPtr, Ordering::*};

/// The levelling can only raise a voice, so it is first turned down: loud ones then come out lower than they went in.
const DOWN_DB: f32 = 14.0;
/// It ends near -25 LUFS, but a normal voice recording has -16 to -19. The limiter holds the peaks of the rest.
const UP_DB: f32 = 8.0;

pub struct Back {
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
        // Every recording starts at the loudness it came in with.
        let adaptive = AdaptiveDigital { initial_gain_db: DOWN_DB - UP_DB, ..Default::default() };
        let down = CaptureLevelAdjustment { pre_gain_factor: 10f32.powf(-DOWN_DB / 20.0), ..Default::default() };
        let config = Config {
            pipeline: Pipeline { maximum_internal_processing_rate: MaxProcessingRate::Rate48kHz, ..Default::default() },
            capture_level_adjustment: level.then_some(down),
            // The limiter is part of this and always on.
            gain_controller2: Some(GainController2 {
                adaptive_digital: level.then_some(adaptive),
                fixed_digital: FixedDigital { gain_db: if level { UP_DB } else { 0.0 } },
                ..Default::default()
            }),
            ..Default::default()
        };
        let stream = StreamConfig::new(rate as u32, channels as u16);
        let buffers = || vec![vec![0.0; rate / 100]; channels];
        let mut back = Self {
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
