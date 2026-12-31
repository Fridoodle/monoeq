---
description: Current state, milestones and next step.
---
# Status

2026-12-31: the engine fork exists in `engine/`, builds, and passes its offline checks. It has run in Windows audio on one headset and one mic, installed and restored with `engine/install.ps1`. It is not installed now. The core of `monoeq.exe` is in `src/Monoeq`, still a library without a window. The noise test bench is in `bench/`, see [[mic-dsp]].

## Milestones
1. **Noise test:** done 2026-12-31. DeepFilterNet3 chosen, RNNoise "little" as the light version, see [[mic-dsp]].
2. **Engine fork:** done 2026-12-31. Source, trimming, own identity, build and offline checks, see `engine/README.md`. The Spotify check with only `DisableProtectedAudioDG=1` had passed before.
3. **Install and echo spike:** done 2026-12-31. EQ is audible, Spotify plays, restore is exact, both instances share one process. Echo cancelling is feasible, but its reduction is not measured, see [[architecture]].
4. **Core:** done 2026-12-31. Profiles, config writer, import of Equalizer APO, REW, AutoEq and GraphicEQ text, safe preamp. The calculated curve matches the built engine within 0.3 dB for every filter type, offline at 48 kHz. Not tried on a live device. Renaming and deleting profiles is left to the popup.
5. **Popup:** MonoClip look, profile switching, bypass, meter, device choice, engine check.
6. **Full mic chain:** echo, DeepFilterNet3 or RNNoise "little" (light), levelling, limiter.
7. **Release:** installer, clean uninstall, licence notices.

Next step: milestone 5, the popup. Tests: `dotnet run --project tests/Monoeq.Tests`, after `engine/build.ps1`. Ask the user before touching the audio devices or service.
