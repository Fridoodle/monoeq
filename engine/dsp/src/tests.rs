use super::*;
use std::alloc::{GlobalAlloc, Layout, System};
use std::cell::Cell;
use std::sync::Mutex;
use std::time::{Duration, Instant};

thread_local!(static ALLOCATIONS: Cell<Option<usize>> = const { Cell::new(None) });
struct Counting;
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCATIONS.with(|a| a.set(a.get().map(|n| n + 1)));
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, memory: *mut u8, layout: Layout) {
        ALLOCATIONS.with(|a| a.set(a.get().map(|n| n + 1)));
        unsafe { System.dealloc(memory, layout) }
    }
}
#[global_allocator]
static COUNTING: Counting = Counting;

/// The reference is shared by the process, so tests that cancel echoes take turns.
static REFERENCE: Mutex<()> = Mutex::new(());

struct Rig {
    mic: Box<Mic>,
    rate: usize,
    channels: usize,
}

impl Rig {
    fn new(rate: usize, channels: usize, settings: u32) -> Self {
        let mut rig = Self { mic: Box::new(Mic::new(rate, channels, channels).unwrap()), rate, channels };
        rig.configure(settings);
        rig
    }
    fn configure(&mut self, settings: u32) {
        unsafe { monoeq_mic_configure(&mut *self.mic, settings) };
    }
    fn block(&mut self, sound: &mut [f32]) {
        let frames = (sound.len() / self.channels) as u32;
        ALLOCATIONS.with(|a| a.set(Some(0)));
        unsafe {
            monoeq_mic_front(&mut *self.mic, sound.as_mut_ptr(), frames);
            monoeq_mic_back(&mut *self.mic, sound.as_mut_ptr(), frames);
        }
        let allocations = ALLOCATIONS.with(|a| a.replace(None)).unwrap();
        assert!(allocations == 0 || self.mic.callback.broken, "{allocations} allocations in the callback");
    }
    /// Lets the worker finish, so that a test runs faster than real time without late blocks.
    fn wait(&self) {
        let s = &self.mic.callback.shared;
        let whole = s.pushed.load(Relaxed) / (self.rate as u64 / 100) * (self.rate as u64 / 100);
        let start = Instant::now();
        while s.settings.load(Relaxed) & FRONT != 0 && s.done.load(Acquire) < whole {
            assert!(start.elapsed() < Duration::from_secs(20), "the worker is stuck");
            std::thread::yield_now();
        }
    }
    /// Feeds a mono sound to all channels and returns the first one.
    fn run(&mut self, sound: &[f32], block: usize) -> Vec<f32> {
        let mut out = Vec::new();
        for x in sound.chunks(block) {
            let mut x: Vec<f32> = x.iter().flat_map(|x| std::iter::repeat_n(*x, self.channels)).collect();
            self.block(&mut x);
            self.wait();
            out.extend(x.iter().step_by(self.channels));
        }
        out
    }
    /// Feeds silence until the noise model has been loaded.
    fn warm(&mut self) {
        let start = Instant::now();
        let ready = |s: &Shared| s.delay.load(Relaxed) >= (s.rate / 100 * if s.settings.load(Relaxed) & NOISE_FULL != 0 { 3 } else { 2 }) as u64;
        while !ready(&self.mic.callback.shared) {
            assert!(start.elapsed() < Duration::from_secs(60), "the model never loaded");
            self.run(&vec![0.0; self.rate / 100], self.rate / 100);
            std::thread::sleep(Duration::from_millis(2));
        }
        self.run(&vec![0.0; self.rate / 2], self.rate / 100);
    }
}

fn noise(mut seed: u32) -> impl FnMut() -> f32 {
    move || {
        seed ^= seed << 13;
        seed ^= seed >> 17;
        seed ^= seed << 5;
        seed as f32 / u32::MAX as f32 * 2.0 - 1.0
    }
}
fn white(len: usize, seed: u32, level: f32) -> Vec<f32> {
    let mut next = noise(seed);
    (0..len).map(|_| next() * level).collect()
}
fn sine(freq: f32, rate: usize, len: usize, level: f32) -> Vec<f32> {
    (0..len).map(|n| (n as f64 * freq as f64 * std::f64::consts::TAU / rate as f64).sin() as f32 * level).collect()
}
fn db(x: &[f32]) -> f64 {
    10.0 * (x.iter().map(|x| f64::from(*x).powi(2)).sum::<f64>() / x.len() as f64).max(1e-12).log10()
}
fn at_level(x: &[f32], level: f64) -> Vec<f32> {
    let gain = 10f64.powf((level - db(x)) / 20.0) as f32;
    x.iter().map(|x| x * gain).collect()
}
/// The speech sample of DeepFilterNet, 48 kHz mono.
fn speech() -> Vec<f32> {
    let mut wav = hound::WavReader::open("../../bench/third_party/deepfilternet/assets/clean_freesound_33711.wav").unwrap();
    assert_eq!((wav.spec().sample_rate, wav.spec().channels), (48_000, 1));
    wav.samples::<i16>().map(|s| s.unwrap() as f32 / 32768.0).collect()
}
/// Lag at which `out` matches `clean` best.
fn lag(clean: &[f32], out: &[f32], max: usize) -> usize {
    let score = |lag: usize| clean[..clean.len() - max].iter().zip(&out[lag..]).map(|(a, b)| f64::from(a * b)).sum::<f64>();
    (0..max).max_by(|a, b| score(*a).total_cmp(&score(*b))).unwrap()
}
/// How far below `clean` the difference to `out` is, in dB, after matching the gain. Also tries it with the high-pass,
/// which turns the phase of deep tones: nobody hears that, but it would count.
fn quality(clean: &[f32], out: &[f32]) -> f64 {
    let dot = |a: &[f32], b: &[f32]| a.iter().zip(b).map(|(a, b)| f64::from(*a) * f64::from(*b)).sum::<f64>();
    let ratio = |clean: &[f32]| {
        let gain = dot(clean, out) / dot(clean, clean);
        let error: f64 = clean.iter().zip(out).map(|(c, o)| (f64::from(*o) - gain * f64::from(*c)).powi(2)).sum();
        10.0 * (gain * gain * dot(clean, clean) / error.max(1e-12)).log10()
    };
    let mut high_pass = worker::HighPass::new(48_000);
    ratio(clean).max(ratio(&clean.iter().map(|x| high_pass.process(*x)).collect::<Vec<_>>()))
}
fn biggest_step(x: &[f32]) -> f32 {
    x.windows(2).map(|w| (w[1] - w[0]).abs()).fold(0.0, f32::max)
}

#[test]
fn without_settings_nothing_changes() {
    let mut rig = Rig::new(48_000, 2, 0);
    let x = white(4800, 1, 1.5);
    assert_eq!(rig.run(&x, 480), x);
    assert!(Mic::new(22_050, 1, 1).is_none() && Mic::new(48_000, 9, 1).is_none());
    // Null is what the engine passes on for such formats.
    unsafe {
        monoeq_mic_configure(null_mut(), 1);
        monoeq_mic_front(null_mut(), null_mut(), 1);
        monoeq_mic_free(null_mut());
    }
}

#[test]
fn high_pass() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(48_000, 1, ECHO);
    for (freq, expected) in [(40.0, -12.3), (80.0, -3.0), (150.0, -0.3), (1000.0, 0.0)] {
        let x = sine(freq, 48_000, 96_000, 0.1);
        let y = rig.run(&x, 480);
        let gain = db(&y[48_000..]) - db(&x[48_000..]);
        println!("{freq} Hz: {gain:.2} dB");
        assert!((gain - expected).abs() < 1.0, "{freq} Hz: {gain}");
    }
}

/// The unprocessed sound must line up with the processed one, for every model and rate.
#[test]
fn delays_are_right() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let voice = speech();
    std::thread::scope(|scope| {
        for (rate, settings) in [(48_000, ECHO), (48_000, NOISE_LIGHT), (48_000, NOISE_FULL), (16_000, NOISE_LIGHT)] {
            let voice = &voice;
            scope.spawn(move || {
                let mut rig = Rig::new(rate, 1, settings);
                if settings != ECHO {
                    rig.warm();
                }
                let voice: Vec<f32> = voice.iter().step_by(48_000 / rate).copied().take(3 * rate).collect();
                let out = rig.run(&voice, rate / 100);
                let measured = lag(&voice, &out, rate / 10);
                let expected = (rig.mic.callback.lag + rig.mic.callback.shared.delay.load(Relaxed)) as usize;
                println!("{rate} Hz, settings {settings}: {measured} samples, assumed {expected}");
                assert!(measured.abs_diff(expected) <= rate / 1000, "{measured} {expected}");
            });
        }
    });
}

#[test]
fn noise_reduction_keeps_the_voice() {
    let voice = at_level(&speech(), -26.0);
    std::thread::scope(|scope| {
        // Rates other than 48 kHz lose what is above their own limit, and the interpolation here is linear.
        for (settings, block, better) in [(NOISE_LIGHT, 480, 0.5), (NOISE_FULL, 480, 3.0), (NOISE_LIGHT, 256, 0.5)] {
            let voice = &voice;
            scope.spawn(move || {
                let mut rig = Rig::new(48_000, 2, settings);
                rig.warm();
                let mut x = vec![0.0; 96_000];
                x.extend(voice);
                x.extend([0.0; 9600]);
                let dirt = at_level(&white(x.len(), 5, 1.0), -41.0);
                let x: Vec<f32> = x.iter().zip(&dirt).map(|(a, b)| a + b).collect();
                let y = rig.run(&x[..x.len() / 3840 * 3840], block);
                let delay = (rig.mic.callback.lag + rig.mic.callback.shared.delay.load(Relaxed)) as usize;
                let part = 96_000..96_000 + voice.len();
                let pause = db(&y[48_000..90_000]);
                let (before, after) = (quality(voice, &x[part.clone()]), quality(voice, &y[part.start + delay..part.end + delay]));
                println!("settings {settings}, blocks of {block}: pause {pause:.1} dB, voice {before:.1} to {after:.1} dB");
                assert!(pause < -60.0 && after > before + better);
            });
        }
    });
}

/// Speech at 44.1 kHz, the rate of many USB microphones.
#[test]
fn resamples() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(44_100, 2, NOISE_LIGHT | LIMIT);
    rig.warm();
    let x = sine(1000.0, 44_100, 44_100, 0.1);
    let y = rig.run(&x, 441);
    assert!(y.iter().all(|y| y.is_finite()));
    // A steady tone is noise to the model, so only the start says something here. Echo alone keeps it.
    let mut rig = Rig::new(44_100, 2, ECHO | LIMIT);
    let y = rig.run(&x, 441);
    let gain = db(&y[22_050..]) - db(&x[22_050..]);
    println!("44.1 kHz: {gain:.2} dB");
    assert!(gain.abs() < 0.5);
}

/// An echo of the headset, at different rates and with a clock that is 100 ppm off.
#[test]
fn echo_is_removed_and_the_voice_kept() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let voice = at_level(&speech(), -26.0);
    let seconds = 16;
    let drift = 1.0001;
    // With pauses, because AEC3 treats a steady sound differently.
    let mut far = white(48_000 * seconds, 7, 1.0);
    far.iter_mut().enumerate().filter(|(n, _)| (*n as f32 / 48_000.0 * 9.4).sin() < -0.3).for_each(|(_, x)| *x *= 0.003);
    let far = at_level(&far, -20.0);
    // Heard 60 ms later, quieter and duller.
    let mut low = 0.0;
    let echo: Vec<f32> = far.iter().map(|x| { low += 0.4 * (x - low); low * 0.3 }).collect();
    let mut rig = Rig::new(48_000, 1, ECHO);
    let mut tap = reference::Tap::new();
    let talk = 12 * 48_000;
    let (mut played, mut out, mut input) = (0.0f64, Vec::new(), Vec::new());
    let mut far_pos = 0;
    for i in 0..seconds * 100 {
        played += 480.0 * drift;
        let end = (played as usize).min(far.len());
        tap.write(&far[far_pos..end], 1, 48_000);
        far_pos = end;
        let at = |n: usize| i * 480 + n;
        let heard = |n: usize| ((at(n) as f64 * drift) as usize).checked_sub(2880).and_then(|n| echo.get(n)).copied().unwrap_or(0.0);
        let spoken = |n: usize| at(n).checked_sub(talk).and_then(|n| voice.get(n)).copied().unwrap_or(0.0);
        let mut x: Vec<f32> = (0..480).map(|n| heard(n) + spoken(n)).collect();
        input.extend(&x);
        rig.block(&mut x);
        rig.wait();
        out.extend(x);
    }
    let echo_only = 8 * 48_000..11 * 48_000;
    let removed = db(&input[echo_only.clone()]) - db(&out[echo_only]);
    let delay = (rig.mic.callback.lag + rig.mic.callback.shared.delay.load(Relaxed)) as usize;
    let voice = &voice[..96_000];
    let (before, after) = (quality(voice, &input[talk..talk + 96_000]), quality(voice, &out[talk + delay..talk + delay + 96_000]));
    println!("echo reduced by {removed:.1} dB, voice {before:.1} to {after:.1} dB");
    assert!(removed > 25.0 && after > 5.0);
}

#[test]
fn echo_without_reference_passes_through() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let voice = at_level(&speech(), -26.0);
    let mut rig = Rig::new(48_000, 1, ECHO);
    let y = rig.run(&voice, 480);
    let n = voice.len() - 48_000;
    let shift = lag(&voice, &y, 4800);
    let gain = db(&y[shift..shift + n]) - db(&voice[..n]);
    println!("no reference: {gain:.2} dB, voice {:.1} dB", quality(&voice[..n], &y[shift..shift + n]));
    assert!(gain.abs() < 0.5);
}

#[test]
fn only_one_headset_stream_is_the_reference() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let (mut a, mut b, mut reader) = (reference::Tap::new(), reference::Tap::new(), reference::Reader::default());
    let mut heard = |a: Option<&mut reference::Tap>, b: Option<&mut reference::Tap>| {
        a.map(|t| t.write(&[0.25; 480], 1, 48_000));
        b.map(|t| t.write(&[0.5; 960], 2, 48_000));
        let mut last = 0.0;
        reader.read(|_, frame| last = frame[0]);
        last
    };
    for _ in 0..200 {
        assert_eq!(heard(Some(&mut a), Some(&mut b)), 0.25);
    }
    let taken = (0..150).position(|_| heard(None, Some(&mut b)) == 0.5);
    assert!(taken.is_some_and(|n| n > 50), "{taken:?}");
    // It hands over at once when it goes away.
    drop(b);
    assert_eq!(heard(Some(&mut a), None), 0.25);
}

#[test]
fn levelling_and_limiter() {
    std::thread::scope(|scope| {
        for level in [-46.0, -26.0, -12.0] {
            scope.spawn(move || {
                let voice: Vec<f32> = at_level(&speech(), level).iter().copied().cycle().take(48_000 * 20).collect();
                let mut rig = Rig::new(48_000, 1, LEVEL | LIMIT);
                let y = rig.run(&voice, 480);
                let (first, last) = (db(&y[..48_000 * 2]), db(&y[48_000 * 14..]));
                println!("voice at {level} dB: first {first:.1}, later {last:.1} dB, peak {:.2}", y.iter().fold(0f32, |m, x| m.max(x.abs())));
                assert!(y.iter().all(|x| x.abs() <= 1.0) && (-20.5..-14.5).contains(&last));
            });
        }
    });
    // Without levelling a normal voice stays as it is, and only peaks are held.
    let voice = at_level(&speech(), -26.0);
    let mut rig = Rig::new(48_000, 1, LIMIT);
    let y = rig.run(&voice, 480);
    let shift = lag(&voice, &y, 480);
    let n = voice.len() - 480;
    println!("limiter only: delay {shift}, {:.1} dB", quality(&voice[..n], &y[shift..shift + n]));
    assert!(quality(&voice[..n], &y[shift..shift + n]) > 30.0);
    let y = rig.run(&sine(1000.0, 48_000, 48_000, 4.0), 480);
    assert!(y.iter().all(|x| x.abs() <= 1.0));
}

/// Whatever came before, a voice ends at the same loudness within two seconds, and noise alone is not raised.
#[test]
fn levelling_forgets() {
    let voice: Vec<f32> = speech().iter().copied().cycle().take(48_000 * 6).collect();
    let levels = [-26.0, -8.0, -26.0, -50.0, -8.0, -50.0, -26.0];
    let mut x: Vec<f32> = levels.iter().flat_map(|level| at_level(&voice, *level)).collect();
    x.iter_mut().zip(white(48_000 * 42, 9, 1.0)).for_each(|(x, n)| *x += n * 0.0002);
    let mut rig = Rig::new(48_000, 2, LEVEL | LIMIT);
    let y = rig.run(&x, 480);
    let ends: Vec<f64> = (0..levels.len()).map(|i| db(&y[48_000 * (i * 6 + 2)..48_000 * (i * 6 + 6)])).collect();
    println!("voices at {levels:?} dB end at {ends:.1?}");
    assert!(y.iter().all(|y| y.abs() <= 1.0));
    assert!(ends.iter().all(|end| (-20.5..-14.5).contains(end)), "{ends:?}");
    let hiss = at_level(&white(48_000 * 10, 4, 1.0), -50.0);
    let y = Rig::new(48_000, 1, LEVEL | LIMIT).run(&hiss, 480);
    println!("hiss at -50 dB: {:.1} dB", db(&y[48_000..]));
    assert!(db(&y[48_000..]) < -45.0);
}

#[test]
fn odd_blocks_and_changing_settings() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(48_000, 2, NOISE_LIGHT | LEVEL | LIMIT);
    rig.warm();
    let mut next = noise(3);
    let tone = sine(200.0, 48_000, 48_000 * 6, 0.1);
    let (mut at, mut out) = (0, Vec::new());
    let steps = [LIMIT, 0, ECHO | LIMIT, ECHO, NOISE_LIGHT | LIMIT, 0, LIMIT];
    for i in 0.. {
        let n = 1 + (next().abs() * 700.0) as usize;
        if at + n > tone.len() {
            break;
        }
        if i % 80 == 79 {
            rig.configure(steps[i / 80 % steps.len()]);
        }
        out.extend(rig.run(&tone[at..at + n], n));
        at += n;
    }
    assert_eq!(out.len(), at);
    // A 200 Hz tone at 0.1 itself moves by 0.0026 per sample. Without the fades a change jumps by up to 0.2.
    println!("biggest step while changing: {:.4}", biggest_step(&out));
    assert!(biggest_step(&out) < 0.02);
}

/// Late blocks: the unprocessed sound fills in at the same delay, without a jump, and processing comes back by itself.
#[test]
fn late_blocks() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(48_000, 1, ECHO | LIMIT);
    let tone = sine(200.0, 48_000, 48_000 * 2, 0.1);
    let mut out = rig.run(&tone[..48_000], 480);
    let settled = rig.mic.callback.late;
    rig.mic.callback.shared.stall_ms.store(60, Relaxed);
    for x in tone[48_000..72_000].chunks(480) {
        let mut x = x.to_vec();
        rig.block(&mut x);
        out.extend(x);
        std::thread::sleep(Duration::from_millis(1));
    }
    let late = rig.mic.callback.late - settled;
    rig.mic.callback.shared.stall_ms.store(0, Relaxed);
    rig.wait();
    let before = rig.mic.callback.late;
    out.extend(rig.run(&tone[72_000..], 480));
    println!("{late} of 50 blocks late, {} after, biggest step {:.4}", rig.mic.callback.late - before, biggest_step(&out[4800..]));
    assert!(late > 40 && rig.mic.callback.late - before <= 3);
    assert!(biggest_step(&out[4800..]) < 0.01);
    assert!((db(&out[52_000..70_000]) - db(&tone[52_000..70_000])).abs() < 0.5);
}

#[test]
fn a_panic_stays_inside() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(48_000, 1, ECHO | LIMIT);
    let tone = sine(200.0, 48_000, 48_000, 0.1);
    rig.run(&tone[..9600], 480);
    rig.mic.callback.shared.explode.store(true, Relaxed);
    let mut out = Vec::new();
    for x in tone[9600..].chunks(480) {
        let mut x = x.to_vec();
        rig.block(&mut x);
        out.extend(x);
        std::thread::sleep(Duration::from_millis(1));
    }
    assert!((db(&out[9600..]) - db(&tone)).abs() < 0.5, "the sound goes on");
}

#[test]
fn bad_numbers_do_not_stick() {
    let _turn = REFERENCE.lock().unwrap_or_else(|e| e.into_inner());
    let mut rig = Rig::new(48_000, 1, ECHO | LEVEL | LIMIT);
    let mut bad = vec![f32::NAN; 480];
    rig.block(&mut bad);
    rig.wait();
    let out = rig.run(&sine(300.0, 48_000, 96_000, 0.1), 480);
    println!("after NaN: {:.1} dB", db(&out[48_000..]));
    assert!(db(&out[48_000..]) > -40.0);
}
