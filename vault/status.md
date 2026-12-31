---
description: Current state, milestones and next step.
---
# Status

2026-12-31: the engine fork exists in `engine/`, builds, and passes its offline checks. It has never been registered or loaded by Windows audio. The noise test bench is in `bench/`, see [[mic-dsp]].

## Milestones
1. **Noise test:** done 2026-12-31. DeepFilterNet3 chosen, RNNoise "little" as the light version, see [[mic-dsp]].
2. **Engine fork:** done 2026-12-31. Source, trimming, own identity, build and offline checks, see `engine/README.md`. The Spotify check with only `DisableProtectedAudioDG=1` had passed before.
3. **Install and echo spike:** register on one headset and one mic with backup and restore, repeat the Spotify check, test the shared process, prove echo cancelling. Needs the user's OK, because it restarts Windows audio.
4. **Core:** profiles, config writer, import of Equalizer APO, REW, AutoEq and GraphicEQ text, automatic safe preamp. Tests on real files.
5. **Popup:** MonoClip look, profile switching, bypass, meter, device choice, engine check.
6. **Full mic chain:** echo, DeepFilterNet3 or RNNoise "little" (light), levelling, limiter.
7. **Release:** installer, clean uninstall, licence notices.

Next step: milestone 3, the install and echo spike. Ask the user before touching the audio devices or service.
