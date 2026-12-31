//! Feeds the same 48 kHz test sounds through one noise reduction model in 10 ms blocks and prints speed, RAM,
//! delay, noise left in pauses and speech quality. Writes level-matched WAV files for listening.

use std::{fs, time::Instant};

const RATE: usize = 48_000;
const BLOCK: usize = 480;
const ASSETS: &str = "third_party/deepfilternet/assets";

#[cfg(not(any(feature = "fastenhancer", feature = "rnnoise", feature = "rnnoise2", feature = "rnnoise2_little", feature = "dpdfnet2", feature = "dfn3")))]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    |x, y| y.copy_from_slice(x)
}

#[cfg(feature = "rnnoise")]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    let mut state = nnnoiseless::DenoiseState::new();
    let mut scaled = [0.0; BLOCK];
    move |x, y| {
        // RNNoise expects 16-bit sample values.
        for (s, x) in scaled.iter_mut().zip(x) {
            *s = x * 32768.0;
        }
        state.process_frame(y, &scaled);
        y.iter_mut().for_each(|y| *y /= 32768.0);
    }
}

#[cfg(any(feature = "rnnoise2", feature = "rnnoise2_little"))]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    use std::ffi::c_void;
    unsafe extern "C" {
        fn rnnoise_get_frame_size() -> i32;
        fn rnnoise_create(model: *mut c_void) -> *mut c_void;
        fn rnnoise_process_frame(state: *mut c_void, out: *mut f32, input: *const f32) -> f32;
    }
    // Never freed: the bench makes a handful and exits.
    let state = unsafe { rnnoise_create(std::ptr::null_mut()) };
    assert!(!state.is_null() && unsafe { rnnoise_get_frame_size() } == BLOCK as i32);
    let mut scaled = [0.0; BLOCK];
    move |x, y| {
        assert!(x.len() == BLOCK && y.len() == BLOCK);
        for (s, x) in scaled.iter_mut().zip(x) {
            *s = x * 32768.0;
        }
        unsafe { rnnoise_process_frame(state, y.as_mut_ptr(), scaled.as_ptr()) };
        y.iter_mut().for_each(|y| *y /= 32768.0);
    }
}

#[cfg(feature = "dpdfnet2")]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    let mut state = dc_denoise::Denoiser::new();
    move |x, y| {
        y.copy_from_slice(x);
        state.process(y.try_into().unwrap());
    }
}

#[cfg(feature = "dfn3")]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    use df::tract::{DfParams, DfTract, RuntimeParams};
    // Thresholds of upstream's command line tool. The library defaults skip network stages, which made the voice
    // up to 9 dB too quiet as soon as there was noise.
    let settings = RuntimeParams::default().with_thresholds(-15.0, 35.0, 35.0);
    let mut state = DfTract::new(DfParams::default(), &settings).unwrap();
    assert_eq!((state.sr, state.hop_size), (RATE, BLOCK));
    move |x, y| {
        let x = ndarray::ArrayView2::from_shape((1, BLOCK), x).unwrap();
        let y = ndarray::ArrayViewMut2::from_shape((1, BLOCK), y).unwrap();
        state.process(x, y).unwrap();
    }
}

#[cfg(feature = "fastenhancer")]
fn model() -> impl FnMut(&[f32], &mut [f32]) {
    use ort::session::{Session, SessionInputValue, builder::GraphOptimizationLevel};
    use ort::value::Tensor;
    use std::collections::VecDeque;
    static RUNTIME: std::sync::OnceLock<ort::environment::Environment> = std::sync::OnceLock::new();
    let runtime = RUNTIME.get_or_init(|| {
        let library = ort::init_from("third_party/onnxruntime/onnxruntime.dll").unwrap();
        library.with_telemetry(false).build().unwrap()
    });
    let label = std::env::args().nth(1).unwrap();
    // The same session settings as upstream's test script.
    let mut session = Session::builder(runtime)
        .unwrap()
        .with_optimization_level(GraphOptimizationLevel::All)
        .unwrap()
        .with_intra_threads(1)
        .unwrap()
        .with_inter_threads(1)
        .unwrap()
        .commit_from_file(format!("third_party/fastenhancer/{label}.onnx"))
        .unwrap();
    let size = |outlet: &ort::value::Outlet| -> Vec<usize> {
        outlet.dtype().tensor_shape().unwrap().iter().map(|n| usize::try_from(*n).unwrap()).collect()
    };
    let hop = size(session.outputs().iter().find(|o| o.name() == "wav_out").unwrap())[1];
    let frame = size(session.inputs().iter().find(|i| i.name() == "wav_in").unwrap())[1];
    // An older export takes overlapping frames, a newer one only the new samples.
    let mut input = VecDeque::from(vec![0.0f32; frame - hop]);
    let mut caches: Vec<SessionInputValue> = (0..)
        .map_while(|n| session.inputs().iter().find(|i| i.name() == format!("cache_in_{n}")))
        .map(|i| {
            let shape = size(i);
            let zeros = vec![0.0f32; shape.iter().product()];
            Tensor::from_array((shape, zeros)).unwrap().into()
        })
        .collect();
    // The hop is not 10 ms, so output has to wait: as short as possible without ever running dry.
    let common = (1..=hop).rev().find(|n| hop % n == 0 && BLOCK % n == 0).unwrap();
    let mut output = VecDeque::from(vec![0.0f32; hop - common]);
    move |x, y| {
        input.extend(x);
        while input.len() >= frame {
            let chunk: Vec<f32> = input.iter().copied().take(frame).collect();
            input.drain(..hop);
            let mut inputs: Vec<(String, SessionInputValue)> =
                vec![("wav_in".into(), Tensor::from_array(([1, frame], chunk)).unwrap().into())];
            inputs.extend(caches.drain(..).enumerate().map(|(n, c)| (format!("cache_in_{n}"), c)));
            // Output 0 is the sound, the rest are the next caches in order.
            let mut out = session.run(inputs).unwrap().into_iter().map(|(_, value)| value);
            output.extend(out.next().unwrap().try_extract_tensor::<f32>().unwrap().1);
            caches.extend(out.map(SessionInputValue::from));
        }
        y.iter_mut().for_each(|y| *y = output.pop_front().unwrap());
    }
}

/// Private memory of this process in bytes.
fn private_bytes() -> usize {
    #[repr(C)]
    #[derive(Default)]
    struct Counters {
        cb: u32,
        faults: u32,
        sizes: [usize; 9], // the last one is PrivateUsage
    }
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetCurrentProcess() -> isize;
        fn K32GetProcessMemoryInfo(process: isize, counters: *mut Counters, cb: u32) -> i32;
    }
    let mut c = Counters::default();
    let cb = size_of::<Counters>() as u32;
    assert!(unsafe { K32GetProcessMemoryInfo(GetCurrentProcess(), &mut c, cb) } != 0);
    c.sizes[8]
}

/// Feeds 20 s of sound at microphone pace, one block every 10 ms, and prints the CPU use.
fn live(input: &[f32]) {
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetCurrentThread() -> isize;
        fn QueryThreadCycleTime(thread: isize, cycles: *mut u64) -> i32;
    }
    // Counts only cycles this thread really ran, unlike a stopwatch, and at the same rate as the time stamp counter.
    let cycles = || {
        let mut c = 0;
        assert!(unsafe { QueryThreadCycleTime(GetCurrentThread(), &mut c) } != 0);
        c
    };
    let stamp = || unsafe { std::arch::x86_64::_rdtsc() };
    let mut run = model();
    let mut out = [0.0; BLOCK];
    let (mut used, mut late, mut blocks) = (0, 0, 0u32);
    let (start, first) = (Instant::now(), stamp());
    for x in input.chunks_exact(BLOCK).take(2000) {
        let due = start + std::time::Duration::from_millis(10) * blocks;
        std::thread::sleep(due.saturating_duration_since(Instant::now()));
        let (before, t) = (cycles(), Instant::now());
        run(x, &mut out);
        used += cycles() - before;
        late += u32::from(t.elapsed().as_millis() >= 10);
        blocks += 1;
    }
    let core = used as f64 / (stamp() - first) as f64 * 100.0;
    let threads = std::thread::available_parallelism().unwrap().get() as f64;
    println!("live: {core:.1}% of one core, {:.2}% of the CPU, {late} of {blocks} blocks over 10 ms", core / threads);
}

fn read(name: &str) -> Vec<f32> {
    let mut wav = hound::WavReader::open(format!("{ASSETS}/{name}")).unwrap();
    let spec = wav.spec();
    assert_eq!(spec.sample_rate as usize, RATE);
    let samples: Vec<f32> = match spec.sample_format {
        hound::SampleFormat::Float => wav.samples::<f32>().map(Result::unwrap).collect(),
        hound::SampleFormat::Int => {
            let full = (1i64 << (spec.bits_per_sample - 1)) as f32;
            wav.samples::<i32>().map(|s| s.unwrap() as f32 / full).collect()
        }
    };
    let ch = spec.channels as usize;
    samples.chunks_exact(ch).map(|f| f.iter().sum::<f32>() / ch as f32).collect()
}

fn write(path: String, x: &[f32], gain: f32) {
    let spec = hound::WavSpec {
        channels: 1,
        sample_rate: RATE as u32,
        bits_per_sample: 16,
        sample_format: hound::SampleFormat::Int,
    };
    let mut wav = hound::WavWriter::create(path, spec).unwrap();
    for x in x {
        wav.write_sample((x * gain * 32767.0).clamp(-32768.0, 32767.0) as i16).unwrap();
    }
    wav.finalize().unwrap();
}

fn db(rms: f64) -> f64 {
    20.0 * rms.max(1e-6).log10() // floor: -120 dB
}

fn rms(x: &[f32]) -> f64 {
    (x.iter().map(|x| f64::from(*x).powi(2)).sum::<f64>() / x.len() as f64).sqrt()
}

fn at_level(mut x: Vec<f32>, level: f64) -> Vec<f32> {
    let gain = (10f64.powf(level / 20.0) / rms(&x)) as f32;
    x.iter_mut().for_each(|x| *x *= gain);
    x
}

/// White noise in -1..1, the same every run.
fn noise(mut seed: u32) -> impl FnMut() -> f32 {
    move || {
        seed ^= seed << 13;
        seed ^= seed >> 17;
        seed ^= seed << 5;
        seed as f32 / u32::MAX as f32 * 2.0 - 1.0
    }
}

fn tone(freq: f32, n: usize) -> f32 {
    (n as f64 * f64::from(freq) * std::f64::consts::TAU / RATE as f64).sin() as f32
}

fn fan(len: usize) -> Vec<f32> {
    let mut white = noise(1);
    let mut low = 0.0;
    (0..len)
        .map(|n| {
            let w = white();
            low += 0.05 * (w - low);
            low + 0.05 * w + 0.03 * tone(118.0, n) + 0.02 * tone(236.0, n) + 0.01 * tone(944.0, n)
        })
        .collect()
}

fn keyboard(len: usize) -> Vec<f32> {
    let mut white = noise(2);
    let mut out = vec![0.0; len];
    let mut at = 0;
    while at < len {
        // Key down, then a softer key up 80 ms later.
        for (start, level) in [(at, 1.0), (at + 3840, 0.4)] {
            let pitch = 1800.0 + 900.0 * white();
            for n in 0..1920.min(len.saturating_sub(start)) {
                let fade = (-(n as f32) / 190.0).exp();
                out[start + n] += level * fade * (white() + 0.6 * tone(pitch, n) + 0.5 * tone(210.0, n));
            }
        }
        at += 8000 + (white().abs() * 9000.0) as usize;
    }
    out
}

fn music(len: usize) -> Vec<f32> {
    let mut white = noise(3);
    let chords = [[220.0, 261.63, 329.63], [174.61, 220.0, 261.63], [261.63, 329.63, 392.0], [196.0, 246.94, 293.66]];
    (0..len)
        .map(|n| {
            let beat = n % (RATE / 2);
            let fade = (-(beat as f32) / 9000.0).exp();
            let pad: f32 = chords[n / (RATE * 2) % 4]
                .iter()
                .map(|f| (1..=6).map(|h| tone(f * h as f32, n) / h as f32).sum::<f32>())
                .sum();
            let hat = white() * (-((n % (RATE / 4)) as f32) / 700.0).exp();
            pad * (0.4 + 0.6 * fade) + 3.0 * tone(55.0, beat) * fade + hat
        })
        .collect()
}

/// Lag in samples at which `out` matches `clean` best.
fn delay(clean: &[f32], out: &[f32], max: usize) -> usize {
    let score = |lag: usize| clean[..clean.len() - max].iter().zip(&out[lag..]).map(|(a, b)| f64::from(a * b)).sum::<f64>();
    let scores: Vec<f64> = (0..max).map(score).collect();
    (0..max).max_by(|a, b| scores[*a].total_cmp(&scores[*b])).unwrap()
}

/// Scale-invariant signal to distortion ratio in dB, and the gain the clean speech came out with in dB.
fn quality(clean: &[f32], out: &[f32]) -> (f64, f64) {
    let dot = |a: &[f32], b: &[f32]| a.iter().zip(b).map(|(a, b)| f64::from(*a) * f64::from(*b)).sum::<f64>();
    let gain = dot(clean, out) / dot(clean, clean);
    let signal = gain * gain * dot(clean, clean);
    let error: f64 = clean.iter().zip(out).map(|(c, o)| (f64::from(*o) - gain * f64::from(*c)).powi(2)).sum();
    (10.0 * (signal / error.max(1e-12)).log10(), db(gain.abs()))
}

fn main() {
    let name = std::env::args().nth(1).expect("usage: bench <label>");
    let speech = read("clean_freesound_33711.wav");
    let room = read("noise_freesound_2530.wav");

    // 4 s pause, speech, 4 s pause, speech, 1 s tail.
    let pause = 4 * RATE;
    let len = (2 * pause + 2 * speech.len() + RATE).next_multiple_of(BLOCK);
    let starts = [pause, 2 * pause + speech.len()];
    let voice = |level: f64| {
        let mut x = vec![0.0; len];
        for s in starts {
            x[s..s + speech.len()].copy_from_slice(&at_level(speech.clone(), level));
        }
        x
    };
    // Upstream's own example: its noise is the noisy file minus the clean one, which is mixed in at gain 2.
    let noisy = read("noisy_snr0.wav");
    let voice_gain = noisy.iter().zip(&speech).map(|(n, s)| n * s).sum::<f32>() / speech.iter().map(|s| s * s).sum::<f32>();
    let mut example = vec![0.0; len];
    for s in starts {
        for (n, e) in example[s..].iter_mut().take(speech.len()).enumerate() {
            *e = noisy[n] - voice_gain * speech[n];
        }
    }
    let example_level = -26.0 - db(rms(&speech)) - db(f64::from(voice_gain));
    example.iter_mut().for_each(|x| *x *= 10f64.powf(example_level / 20.0) as f32);
    let real: Vec<f32> = room.iter().copied().cycle().take(len).collect();
    let cases = [
        ("clean", voice(-26.0), vec![0.0; len]),
        ("quiet", voice(-46.0), at_level(fan(len), -62.0)),
        ("fan", voice(-26.0), at_level(fan(len), -41.0)),
        ("keyboard", voice(-26.0), at_level(keyboard(len), -41.0)),
        ("music", voice(-26.0), at_level(music(len), -41.0)),
        ("real", voice(-26.0), at_level(real, -36.0)),
        ("example", voice(-26.0), example),
    ];

    if std::env::args().nth(2).as_deref() == Some("live") {
        let (_, clean, dirt) = &cases[5];
        return live(&clean.iter().zip(dirt).map(|(a, b)| a + b).collect::<Vec<_>>());
    }

    let before = private_bytes();
    let load = Instant::now();
    let mut run = model();
    let load = load.elapsed();
    let mut warm = [0.0; BLOCK];
    for _ in 0..100 {
        run(&[0.001; BLOCK], &mut warm);
    }
    println!("load {:.0} ms, private RAM {:.1} MB", load.as_secs_f64() * 1e3, (private_bytes() - before) as f64 / 1e6);
    drop(run);

    fs::create_dir_all("out/wav").unwrap();
    let mut lag = 0;
    println!("case      avg_us  p99.9  worst | pause_in pause_out dB | SI-SDR in   out | speech gain dB");
    for (case, clean, dirt) in &cases {
        let input: Vec<f32> = clean.iter().zip(dirt).map(|(a, b)| a + b).collect();
        let mut out = vec![0.0; len];
        let mut run = model();
        let mut times: Vec<f64> = input
            .chunks_exact(BLOCK)
            .zip(out.chunks_exact_mut(BLOCK))
            .map(|(x, y)| {
                let t = Instant::now();
                run(x, y);
                t.elapsed().as_secs_f64() * 1e6
            })
            .collect();
        assert!(out.iter().all(|x| x.is_finite()));
        if *case == "clean" {
            let part = starts[1]..starts[1] + 3 * RATE;
            lag = delay(&clean[part.clone()], &out[part], RATE / 10);
        }
        times.sort_by(f64::total_cmp);
        let avg = times.iter().sum::<f64>() / times.len() as f64;
        // The second pause, without its first second (speech tail, model settling) and its last 0.1 s (lookahead).
        let quiet = pause + speech.len() + RATE..starts[1] - RATE / 10;
        let spoken = starts[1]..starts[1] + speech.len();
        let shifted = spoken.start + lag..spoken.end + lag;
        let (sdr_in, _) = quality(&clean[spoken.clone()], &input[spoken.clone()]);
        let (sdr_out, gain) = quality(&clean[spoken.clone()], &out[shifted]);
        println!(
            "{case:9} {avg:6.0} {:6.0} {:6.0} | {:8.1} {:9.1}    | {sdr_in:9.1} {sdr_out:5.1} | {gain:6.1}",
            times[times.len() * 999 / 1000],
            times[times.len() - 1],
            db(rms(&input[quiet.clone()])),
            db(rms(&out[quiet])),
        );
        // Same speech level in every file: undo the model's gain, bring the voice to -26 dBFS.
        let match_gain = 10f64.powf((-26.0 - db(rms(&clean[spoken])) - gain) / 20.0) as f32;
        write(format!("out/wav/{case}_{name}.wav"), &out, match_gain);
    }
    println!("delay {lag} samples = {:.1} ms", lag as f64 * 1e3 / RATE as f64);
}

#[test]
fn metrics() {
    let mut white = noise(9);
    let clean: Vec<f32> = (0..20_000).map(|_| white()).collect();
    let mut late = vec![0.0; 123];
    late.extend(clean.iter().map(|x| x * 0.5));
    assert_eq!(delay(&clean, &late, 1000), 123);
    let (sdr, gain) = quality(&clean, &late[123..]);
    assert!(sdr > 100.0 && (gain + 6.02).abs() < 0.01);
    let dirty: Vec<f32> = clean.iter().map(|x| x + 0.1 * white()).collect();
    assert!((quality(&clean, &dirty).0 - 20.0).abs() < 0.5);
}
