//! High-pass, echo cancelling and noise reduction, on a thread of their own because DeepFilterNet3 allocates memory.

use crate::reference::Reader;
use crate::{ECHO, FRONT, NOISE_FULL, NOISE_LIGHT, Shared, get, set};
use df::tract::{DfParams, DfTract, RuntimeParams};
use ndarray::{ArrayView2, ArrayViewMut2};
use sonora::config::{EchoCanceller, MaxProcessingRate, Pipeline};
use sonora::{AudioProcessing, Config, StreamConfig};
use sonora_common_audio::push_sinc_resampler::PushSincResampler;
use std::ffi::c_void;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::atomic::{AtomicU64, Ordering::*};
use std::sync::{Arc, Mutex};
use std::thread::{Builder, JoinHandle, Thread, park};

/// 10 ms at the 48 kHz that both noise models need.
const FRAME: usize = 480;

#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetCurrentThread() -> isize;
    fn SetThreadPriority(thread: isize, priority: i32) -> i32;
    fn GetModuleHandleExW(flags: u32, address: *const c_void, module: *mut isize) -> i32;
}

unsafe extern "C" {
    fn rnnoise_create(model: *mut c_void) -> *mut c_void;
    fn rnnoise_destroy(state: *mut c_void);
    fn rnnoise_process_frame(state: *mut c_void, out: *mut f32, input: *const f32) -> f32;
}

struct Light(*mut c_void);

impl Light {
    fn new() -> Option<Self> {
        let state = unsafe { rnnoise_create(std::ptr::null_mut()) };
        (!state.is_null()).then_some(Self(state))
    }
    fn process(&mut self, sound: &mut [f32; FRAME]) {
        // RNNoise expects 16-bit sample values.
        let input = sound.map(|x| x * 32768.0);
        unsafe { rnnoise_process_frame(self.0, sound.as_mut_ptr(), input.as_ptr()) };
        sound.iter_mut().for_each(|x| *x /= 32768.0);
    }
}

impl Drop for Light {
    fn drop(&mut self) {
        unsafe { rnnoise_destroy(self.0) };
    }
}

struct Full(Box<DfTract>);
// It is only ever used by the one thread that owns it.
unsafe impl Send for Full {}

/// Loaded models that no microphone uses. Loading takes up to seconds, so one stays here for the next recording.
static SPARE: Mutex<Vec<Full>> = Mutex::new(Vec::new());

fn spare() -> std::sync::MutexGuard<'static, Vec<Full>> {
    SPARE.lock().unwrap_or_else(|poisoned| poisoned.into_inner())
}

impl Full {
    fn load() {
        // The library defaults skip network stages, which makes the voice up to 9 dB too quiet in noise.
        let settings = RuntimeParams::default().with_thresholds(-15.0, 35.0, 35.0);
        if let Ok(model) = DfTract::new(DfParams::default(), &settings)
            && (model.sr, model.hop_size) == (48_000, FRAME)
        {
            spare().push(Self(Box::new(model)));
        }
    }

    fn process(&mut self, sound: &mut [f32; FRAME]) {
        let input = *sound;
        let input = ArrayView2::from_shape((1, FRAME), &input).unwrap();
        self.0.process(input, ArrayViewMut2::from_shape((1, FRAME), sound).unwrap()).unwrap();
    }

    /// Keeps the model for the next recording, without the sound of this one.
    fn retire(mut self) {
        (0..10).for_each(|_| self.process(&mut [0.0; FRAME]));
        let mut spare = spare();
        if spare.is_empty() {
            spare.push(self);
        }
    }
}

enum Model {
    None,
    Light(Light),
    Full(Full),
}

/// Second-order Butterworth high-pass at 80 Hz.
pub struct HighPass {
    b: f32,
    a: [f32; 2],
    z: [f32; 2],
}

impl HighPass {
    pub fn new(rate: usize) -> Self {
        let (sin, cos) = (std::f64::consts::TAU * 80.0 / rate as f64).sin_cos();
        let alpha = sin * std::f64::consts::FRAC_1_SQRT_2;
        let a0 = 1.0 + alpha;
        Self { b: ((1.0 + cos) / 2.0 / a0) as f32, a: [(-2.0 * cos / a0) as f32, ((1.0 - alpha) / a0) as f32], z: [0.0; 2] }
    }
    pub fn process(&mut self, x: f32) -> f32 {
        let y = self.b * x + self.z[0];
        self.z = [-2.0 * self.b * x - self.a[0] * y + self.z[1], self.b * x - self.a[1] * y];
        y
    }
}

/// 10 ms frames in which the headset was heard as reference, over all microphones.
static REFERENCED: AtomicU64 = AtomicU64::new(0);

pub fn referenced() -> u64 {
    REFERENCED.load(Relaxed) / 100
}

struct Stage {
    shared: Arc<Shared>,
    settings: u32,
    pos: u64,
    high_pass: HighPass,
    apm: AudioProcessing,
    reference: Reader,
    model: Model,
    loading: bool,
    resampler: Option<PushSincResampler>,
    /// At the rate of the microphone.
    frame: Vec<f32>,
}

/// Also converts the microphone's rate to 48 kHz.
fn processing(echo: bool) -> AudioProcessing {
    let config = Config {
        pipeline: Pipeline { maximum_internal_processing_rate: MaxProcessingRate::Rate48kHz, ..Default::default() },
        // Its own high-pass would be a second one.
        echo_canceller: echo.then(|| EchoCanceller { enforce_high_pass_filtering: false, ..Default::default() }),
        ..Default::default()
    };
    let stream = StreamConfig::new(48_000, 1);
    AudioProcessing::builder().config(config).capture_config(stream).render_config(stream).build()
}

impl Stage {
    fn new(shared: Arc<Shared>) -> Self {
        let len = shared.rate / 100;
        Self {
            high_pass: HighPass::new(shared.rate),
            settings: 0,
            pos: 0,
            apm: processing(false),
            reference: Reader::default(),
            model: Model::None,
            loading: false,
            resampler: (len != FRAME).then(|| PushSincResampler::new(FRAME, len)),
            frame: vec![0.0; len],
            shared,
        }
    }

    /// Processes the next 10 ms if they have arrived.
    fn step(&mut self) -> bool {
        let len = self.frame.len();
        let shared = self.shared.clone();
        let behind = shared.pushed.load(Acquire) - self.pos;
        let wanted = shared.settings.load(Acquire) & FRONT;
        if behind < len as u64 || wanted == 0 {
            return false;
        }
        // Sound that is over is not worth processing: after a break, or on a PC that cannot keep up.
        let skipped = behind > 10 * len as u64;
        if skipped {
            self.pos += behind - behind % len as u64 - len as u64;
        }
        if self.configure(wanted) || skipped {
            // The output before this point belongs to another delay, and new stages start with silence.
            let delay = self.delay();
            shared.from.store(self.pos + delay + len as u64, Release);
            shared.delay.store(delay, Release);
        }

        #[cfg(test)]
        {
            std::thread::sleep(std::time::Duration::from_millis(shared.stall_ms.load(Relaxed) as u64));
            assert!(!shared.explode.load(Relaxed), "test");
        }

        for (i, x) in self.frame.iter_mut().enumerate() {
            *x = self.high_pass.process(get(&shared.input, self.pos + i as u64));
        }
        let mut sound = [0.0; FRAME];
        let (device, internal) = (StreamConfig::new(shared.rate as u32, 1), StreamConfig::new(48_000, 1));
        if self.settings & ECHO != 0 {
            let apm = &mut self.apm;
            let playing = self.reference.read(|rate, frame| {
                let stream = StreamConfig::new(rate, 1);
                let mut unused = [0.0; 3840];
                apm.process_render_f32_with_config(&[frame], &stream, &stream, &mut [&mut unused[..frame.len()]]).unwrap();
            });
            REFERENCED.fetch_add(u64::from(playing), Relaxed);
        }
        self.apm.process_capture_f32_with_config(&[&self.frame], &device, &internal, &mut [&mut sound]).unwrap();
        match &mut self.model {
            Model::None => {}
            Model::Light(model) => model.process(&mut sound),
            Model::Full(model) => model.process(&mut sound),
        }
        match &mut self.resampler {
            Some(resampler) => _ = resampler.resample(&sound, &mut self.frame),
            None => self.frame.copy_from_slice(&sound),
        }
        for (i, x) in self.frame.iter().enumerate() {
            set(&shared.output, self.pos + i as u64, *x);
        }
        self.pos += len as u64;
        shared.done.store(self.pos, Release);
        true
    }

    /// Returns whether anything changed. The old noise model stays in use until the new one is loaded.
    fn configure(&mut self, wanted: u32) -> bool {
        let echo = (wanted ^ self.settings) & ECHO != 0;
        if echo {
            self.apm = processing(wanted & ECHO != 0);
        }
        self.settings = wanted;
        let next = match (&self.model, wanted & (NOISE_LIGHT | NOISE_FULL)) {
            (Model::None, 0) | (Model::Light(_), NOISE_LIGHT) | (Model::Full(_), NOISE_FULL) => None,
            (_, NOISE_FULL) => {
                let model = spare().pop();
                if model.is_none() && !self.loading {
                    self.loading = true;
                    // The thread may outlive this microphone, so the DLL must stay loaded.
                    const PIN: u32 = 1;
                    const FROM_ADDRESS: u32 = 4;
                    let pinned = unsafe { GetModuleHandleExW(PIN | FROM_ADDRESS, Full::load as *const c_void, &mut 0) };
                    if pinned != 0 {
                        let _ = Builder::new().name("monoeq model".into()).spawn(|| catch_unwind(Full::load).is_ok());
                    }
                }
                model.map(Model::Full)
            }
            (_, NOISE_LIGHT) => Light::new().map(Model::Light),
            _ => Some(Model::None),
        };
        let Some(next) = next else { return echo };
        self.loading = false;
        self.retire(next);
        true
    }

    fn retire(&mut self, next: Model) {
        if let Model::Full(model) = std::mem::replace(&mut self.model, next) {
            model.retire();
        }
    }

    /// Checked by the test `delays_are_right`.
    fn delay(&self) -> u64 {
        let model = match self.model {
            Model::None => 0,
            Model::Light(_) => 2 * FRAME,
            Model::Full(_) => 3 * FRAME,
        };
        let echo = if self.settings & ECHO != 0 { 427 } else { 0 };
        // Half of the 32 samples that each resampler looks at.
        let resampling = if self.resampler.is_some() { 16 + 16 * self.shared.rate / 48_000 } else { 0 };
        ((model + echo) * self.shared.rate / 48_000 + resampling) as u64
    }
}

pub struct Worker(Option<JoinHandle<()>>);

impl Worker {
    /// Does nothing until sound arrives, because Windows also creates instances that never get any.
    pub fn start(shared: Arc<Shared>) -> Option<Self> {
        let run = move || {
            const TIME_CRITICAL: i32 = 15;
            unsafe { SetThreadPriority(GetCurrentThread(), TIME_CRITICAL) };
            // Fading networks otherwise compute with denormal numbers, which are very slow.
            #[allow(deprecated)]
            unsafe {
                use std::arch::x86_64::{_mm_getcsr, _mm_setcsr};
                _mm_setcsr(_mm_getcsr() | 0x8040);
            }
            // After a panic the callback finds no more output and plays the unprocessed sound.
            let _ = catch_unwind(AssertUnwindSafe(|| {
                let mut stage = None;
                while !shared.quit.load(Acquire) {
                    if shared.settings.load(Acquire) & FRONT == 0 || shared.pushed.load(Acquire) == 0 {
                        park();
                    } else if !stage.get_or_insert_with(|| Stage::new(shared.clone())).step() {
                        park();
                    }
                }
                if let Some(mut stage) = stage {
                    stage.retire(Model::None);
                }
            }));
        };
        Builder::new().name("monoeq mic".into()).spawn(run).ok().map(|handle| Self(Some(handle)))
    }

    pub fn thread(&self) -> Thread {
        self.0.as_ref().unwrap().thread().clone()
    }
}

impl Drop for Worker {
    fn drop(&mut self) {
        if let Some(handle) = self.0.take() {
            handle.thread().unpark();
            let _ = handle.join();
        }
    }
}
