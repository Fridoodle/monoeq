---
description: Current state, milestones and next step.
---
# Status

2026-12-31: the engine fork exists in `engine/`, builds, and passes its offline checks. It has run in Windows audio on one headset and one mic, installed and restored with `engine/install.ps1`. It is not installed now. `monoeq.exe` with its popup is in `src/Monoeq`. The noise test bench is in `bench/`, see [[mic-dsp]].

## Milestones
1. **Noise test:** done 2026-12-31. DeepFilterNet3 chosen, RNNoise "little" as the light version, see [[mic-dsp]].
2. **Engine fork:** done 2026-12-31. Source, trimming, own identity, build and offline checks, see `engine/README.md`. The Spotify check with only `DisableProtectedAudioDG=1` had passed before.
3. **Install and echo spike:** done 2026-12-31. EQ is audible, Spotify plays, restore is exact, both instances share one process. Echo cancelling is feasible, but its reduction is not measured, see [[architecture]].
4. **Core:** done 2026-12-31. Profiles, config writer, import of Equalizer APO, REW, AutoEq and GraphicEQ text, safe preamp. The calculated curve matches the built engine within 0.3 dB for every filter type, offline at 48 kHz. Not tried on a live device. 
5. **Popup:** done 2026-12-31. MonoClip look, profile switching, bypass, microphone level, device choice, engine check, import, rename, delete, EQ curve, see [[design]]. Tried on screen at 100 % scaling with the engine not installed. Not tried: changing the sound of a live device from the popup, other scalings, a Bluetooth microphone.
6. **Full mic chain:** built and checked offline 2026-12-31, see [[mic-dsp]]. Echo, DeepFilterNet3 or RNNoise "little", levelling, limiter, the `Mic:` command, and the popup controls. Not tried on a live device yet, including slot 6 and switching profiles from the popup.
7. **Release:** installer, Start menu entry, program icon, clean uninstall, licence notices. Publish with ReadyToRun and measure the start: a debug build took 1.5 to 2 s on a busy PC.

Next step: the live test of milestone 6. Start the popup: `dotnet run --project src/Monoeq`. Tests: `dotnet run --project tests/Monoeq.Tests`, after `engine/build.ps1`. The SDK is in `%LOCALAPPDATA%\MonoClipBuild\dotnet`, not on the PATH. Ask the user before touching the audio devices or service.
