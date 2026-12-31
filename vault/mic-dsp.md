---
description: Candidates for noise reduction, echo cancelling and levelling. Performance figures are the authors' claims, not ours.
---
# Mic DSP

| Candidate | Licence | Claimed cost | Notes |
|---|---|---|---|
| [RNNoise VST](https://github.com/werman/noise-suppression-for-voice) | GPL-3.0 | ~2% of a core, 30 ms delay | Mature, 48 kHz only, voice can sound robotic. Baseline and fallback |
| [DPDFNet2 + AGC2 VST2](https://github.com/ARareUsername/dpdfnet2-agc2-vst2) | GPL-3.0 | ~1.7% CPU, ~20 MB RAM, 7 MB DLL | Neural, made for Equalizer APO, includes levelling. First published 2026-12-29 with almost no users: review the source and build it ourselves |
| [DeepFilter Voice](https://github.com/delosangeles055/deepfilter-voice) | MIT | ~16% of a core, 40 ms delay | DeepFilterNet3. Cleaner than RNNoise in its author's test, but heavy (50 MB) |
| [DeepFilterNet-VST](https://github.com/Rygtx/DeepFilterNet-VST) | AGPL-3.0 | not stated | Most used DeepFilterNet build |

CPU figures use different PCs and definitions, so they are not comparable.

## Performance test (user's decision: test RNNoise, DPDFNet2 and DeepFilterNet3)
Feed the same 48 kHz recordings through each one in 10 ms blocks: quiet speech, keyboard, fan, music bleeding in, silence. Record per model: average and worst time per block, RAM, delay, DLL size, and noise left in pauses. Save level-matched output files so the user can judge the voice by a blind listen. Speed alone does not decide it.

## Building blocks

- **Model:** [DPDFNet](https://github.com/ceva-ip/DPDFNet), Apache-2.0, `dpdfnet2_48khz_hr`.
- **Echo and levelling:** [sonora](https://github.com/dignifiedquire/sonora), BSD-3-Clause, a Rust port of WebRTC audio processing. `sonora-aec3` cancels echo; `sonora-agc2` levels speech and limits.
- Everything runs at 48 kHz in 10 ms frames. Other rates need resampling or must pass through visibly.

## Order
High-pass 80 Hz, echo cancelling, noise reduction, optional tone EQ, levelling, limiter. Echo comes before noise reduction because the canceller needs a linear path. Levelling comes last so it does not raise noise.

## Known limits
- Echo cancelling reduces acoustic or electrical bleed into the mic. It does not fix wrong routing, such as Stereo Mix or a virtual mixer sending desktop audio to the mic.
- Turn off noise suppression, echo cancelling and gain control in Discord to avoid processing twice.
