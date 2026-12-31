---
description: Candidates for noise reduction, echo cancelling and levelling. The first table holds the authors' claims, the performance test our own figures.
---
# Mic DSP

| Candidate | Licence | Claimed cost | Notes |
|---|---|---|---|
| [RNNoise VST](https://github.com/werman/noise-suppression-for-voice) | GPL-3.0 | ~2% of a core, 30 ms delay | Mature, 48 kHz only, voice can sound robotic. Baseline and fallback |
| [DPDFNet2 + AGC2 VST2](https://github.com/ARareUsername/dpdfnet2-agc2-vst2) | GPL-3.0 | ~1.7% CPU, ~20 MB RAM, 7 MB DLL | Neural, made for Equalizer APO, includes levelling. First published 2026-12-29 with almost no users: review the source and build it ourselves |
| [DeepFilter Voice](https://github.com/delosangeles055/deepfilter-voice) | MIT | ~16% of a core, 40 ms delay | DeepFilterNet3. Cleaner than RNNoise in its author's test, but heavy (50 MB) |
| [DeepFilterNet-VST](https://github.com/Rygtx/DeepFilterNet-VST) | AGPL-3.0 | not stated | Most used DeepFilterNet build |

CPU figures use different PCs and definitions, so they are not comparable.

## Performance test
Bench: `bench/run.sh`. It fetches the pinned sources, feeds the same 48 kHz sounds through every model in 10 ms blocks, and writes `out/results.txt` plus a listening set in `out/listen/`, named by sound and model.

Result of 2026-12-31. Speech -26 dBFS. Pause figures are dBFS, with -41 going in. Accuracy is SI-SDR in dB, with 15 going in, higher is better.

| Model | Delay | Time per 10 ms block, quietest to busy PC | Pause: keyboard | Pause: music | Accuracy: fan | Accuracy: keyboard | Test program |
|---|---|---|---|---|---|---|---|
| RNNoise, 2018 weights | 10 ms | 0.04 to 0.14 ms | -51 | -44 | 16.4 | 16.7 | 1.2 MB |
| RNNoise 0.2, weights of 2025-01-30 | 20 ms | 0.13 to 0.42 ms | -103 | -114 | 16.4 | 17.7 | 3.9 MB |
| **Same, "little"** (chosen, light) | 20 ms | 0.08 to 0.24 ms | -103 | -116 | 16.2 | 17.6 | 1.9 MB |
| DPDFNet2 | 50 ms | 1.3 to 3.7 ms | -120 | -110 | 21.7 | 25.2 | 6.4 MB |
| **DeepFilterNet3** (chosen) | 30 ms | 0.8 to 3.6 ms | -72 | -69 | 20.6 | 23.2 | 24.6 MB |
| FastEnhancer Base | 21 ms | 1.1 to 2.4 ms | -110 | -119 | 20.2 | 23.7 | 0.4 MB model |
| FastEnhancer Small | 21 ms | 1.2 to 2.9 ms | -88 | -120 | 20.1 | 24.5 | 0.9 MB model |
| FastEnhancer Medium | 18 ms | 3.7 to 6.8 ms | -85 | -68 | 21.5 | 26.2 | 2.1 MB model |

FastEnhancer sizes leave out ONNX Runtime 1.32 (`onnxruntime.dll`, 20.6 MB), which runs it in the bench.

- **CPU use at mic pace** (24-thread laptop CPU, two runs of 20 s each): DeepFilterNet3 20.9 to 27.4% of one core (0.87 to 1.14% of the whole CPU), 4 of 4000 blocks late. DPDFNet2 16.1 to 19.5%, 2 late. RNNoise "little" 1.7 to 2.6%, none late.
- **CPU use, second session** (two runs of 20 s, other apps using 24 to 50% of the CPU): FastEnhancer Small 18.5 and 33.6% of one core, 1 and 48 of 2000 blocks late. Base 12.5 and 15.2%, 2 and 0 late. Medium 48.8 and 53.7%, 98 and 283 late. DeepFilterNet3 17.0 and 13.5%, none late. The spread is large, so repeat on an idle PC and at audio priority.
- **Block times are provisional:** other apps kept 20 to 60% of the CPU busy. DPDFNet2 and DeepFilterNet3 had single blocks over the 10 ms limit; no RNNoise version did. The bench runs at normal priority, the audio engine does not. Repeat on an idle PC.
- **Sounds are a stand-in:** one speaker; fan, keyboard and music are generated. Not yet tried with the user's mic.
- SI-SDR punishes phase changes that the ear may not notice, so it can undersell RNNoise. The blind listen decides.
- **Blind listen, 2026-12-31:** for the `real` sound the user preferred DPDFNet2 and DeepFilterNet3 over all three RNNoise versions. Third was RNNoise with the 2018 weights, ahead of both newer versions, although those leave less noise. Later the same day, listening with names shown, the user found FastEnhancer Small best of all.
- DeepFilterNet3 needs the thresholds -15/35/35 of its command line tool. The library defaults made the voice up to 9 dB too quiet in noise.
- The 2018 weights are what the Rust crate `nnnoiseless` contains. The new weights need the C code of [xiph/rnnoise](https://github.com/xiph/rnnoise), BSD-3-Clause, which builds with MSVC.

## Using the chosen models
**DeepFilterNet3 (main)**
- Its `process` function allocates memory on every block, which the real-time rule forbids. Run it on a worker thread with ring buffers, or rework it. A worker adds delay on top of the 30 ms.
- Loading took 1 to 2.6 s on a busy PC, so load it off the audio thread and pass sound through until it is ready.
- Single blocks took over 10 ms on a busy PC. What plays when a block is late: see [[architecture]].
- Set the thresholds to -15/35/35, see above. Licence: MIT or Apache-2.0.

**RNNoise 0.2 "little" (light)**
- C code, linked with the weights file `rnnoise_data_little.c`. 20 ms delay, 1.7 to 2.6% of one core. Licence: BSD-3-Clause.
- Check its process function for allocations before it runs in the callback.
- In the listening test on `real`, the user ranked the 2018 weights above it.

**Not used**
- FastEnhancer Small: the user's favourite by ear and 21 ms delay, but more CPU and late blocks, needs ONNX Runtime (20.6 MB, telemetry on by default), weak on quiet voices, and its weights have no clear licence.
- UL-UNAS: not tested, 16 kHz only, so it would cut everything above 8 kHz.

## Building blocks

- **Noise models:** [DeepFilterNet](https://github.com/Rikorose/DeepFilterNet), crate `libDF` with its own locked `tract` 0.21.4, since newer versions do not compile; and [RNNoise](https://github.com/xiph/rnnoise). Pinned commits are in `bench/run.sh`.
- **Echo and levelling:** [sonora](https://github.com/dignifiedquire/sonora), BSD-3-Clause, a Rust port of WebRTC audio processing. `sonora-aec3` cancels echo; `sonora-agc2` limits peaks.
- Everything runs at 48 kHz in 10 ms frames. Other rates need resampling or must pass through visibly.

## Order
High-pass 80 Hz, echo cancelling, noise reduction, optional tone EQ, levelling, limiter. Echo comes before noise reduction because the canceller needs a linear path. Levelling comes last so it does not raise noise.

## Built chain
Measured offline 2026-12-31 with the tests of `engine/dsp` and `Benchmark`, on generated sounds and one speech sample.

| What | Result |
|---|---|
| Delay at 48 kHz | noise light 30 ms, full 50 ms, echo adds 9 ms; echo alone 19 ms |
| White noise in pauses, -41 dBFS in | light -77, full -120 dBFS |
| Voice accuracy in that noise, 15 dB in | light 17, full 19 dB |
| Echo at 60 ms, clocks 100 ppm apart | 38 dB lower; 58 dB through two engine instances on one clock |
| Voice during echo | accuracy falls from 10 to 6 dB, so the voice changes while the headset plays loudly |
| Levelling | voices at -46, -26 and -12 dBFS end at -18.3, -17.0 and -16.2 dBFS. With -26, -8 and -50 dBFS following each other, each part ends between -20.0 and -16.2 from its third second on |
| Full chain at mic pace, busy PC, 10 ms per block | 50 to 73% of one core, 59 to 230 of 1500 blocks late in five runs |
| Same with 20 ms per block (built) | 64 to 72% of one core, 6 or 7 of 1500 blocks late in three runs |

- Levelling is our own (`Leveller` in `back.rs`) since 2027-01-01 and aims at a fixed loudness, about -17 dBFS. It measures the last 0.4 s of speech, turns down within 0.05 s and up within 0.5 s, and holds the gain in pauses. AGC2 was dropped for this because it adapts by at most 6 dB per second and remembers loud speech for long; only its limiter is still used. The gain is limited to 40 dB, and so that background noise stays below -40 dBFS: with noise reduction off in a loud room, a whisper therefore stays quieter.
- `Benchmark` switches off Windows' power throttling for itself. Otherwise Windows 11 can give it a 15.6 ms timer, sound arrives in bursts, and a third of the blocks count as late.
- RNNoise is built without AVX2, because a CPU without it would crash the audio engine.
- DeepFilterNet3 only loads in a release build: a debug check in `tract` rejects the model.

**Live, 2026-12-31**, mic at 44.1 kHz and headset at 48 kHz on one USB device, recorded while the popup switched profiles:
- **Echo:** with an earcup on the mic, noise bursts at -58.6 dBFS fell to -75.9, about 19 dB less after subtracting the room noise. One gap in a 29 s recording, cause unknown.
- **Noise:** room at -69 dBFS; light -105, full -75 to -102. The room was not controlled, so these are rough.
- **CPU of `audiodg.exe`,** share of one core: nothing 7%, light 12%, full 22 to 45%, all three 46%. Memory 27 MB before, about 56 MB after loading the full model.
- **Late blocks unknown:** the engine logs its count only when Windows closes the instance, and it kept one instance open throughout.
- **Voice:** the user called it good.

## Known limits
- Echo cancelling reduces acoustic or electrical bleed into the mic. It does not fix wrong routing, such as Stereo Mix or a virtual mixer sending desktop audio to the mic.
- Turn off noise suppression, echo cancelling and gain control in Discord to avoid processing twice.
