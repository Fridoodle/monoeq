---
description: Current state, milestones and next step.
---
# Status

2026-12-31: the engine fork exists in `engine/`, builds, and passes its offline checks. It has run in Windows audio on one headset and one mic, installed with `engine/install.ps1`. On 2027-01-01 it was found fully removed, cause unknown, and was installed again the same day from the current build. While the window recorded with all effects on, `audiodg.exe` used about 78% of one core over 4 s, more than the 46% of the first live test. Check before installing again. `monoeq.exe` with its popup is in `src/Monoeq`. The noise test bench is in `bench/`, see [[mic-dsp]].

Popup rework, 2027-01-01: movable window with tabs, templates and draggable EQ, see [[design]]. Checked on screen at 100 % scaling with a temporary settings folder: dragging a dot and the window, minimizing, losing the focus, second start. Not tried: how the templates sound, dragging a dot on a live device, other scalings.

Second rework, 2027-01-01: fixed loudness in the engine, no profiles, noise slider, import and export, notification on closing. Built and tested offline. The engine with the new levelling was installed the same day. Not tried: the levelling on a real voice, the open import menu on screen.

## Milestones
1. **Noise test:** done 2026-12-31. DeepFilterNet3 chosen, RNNoise "little" as the light version, see [[mic-dsp]].
2. **Engine fork:** done 2026-12-31. Source, trimming, own identity, build and offline checks, see `engine/README.md`. The Spotify check with only `DisableProtectedAudioDG=1` had passed before.
3. **Install and echo spike:** done 2026-12-31. EQ is audible, Spotify plays, restore is exact, both instances share one process. Echo cancelling is feasible, but its reduction is not measured, see [[architecture]].
4. **Core:** done 2026-12-31. Profiles, config writer, import of Equalizer APO, REW, AutoEq and GraphicEQ text, safe preamp. The calculated curve matches the built engine within 0.3 dB for every filter type, offline at 48 kHz. Not tried on a live device. 
5. **Popup:** done 2026-12-31. MonoClip look, profile switching, bypass, microphone level, device choice, engine check, import, rename, delete, EQ curve, see [[design]]. Tried on screen at 100 % scaling with the engine not installed. Not tried: changing the sound of a live device from the popup, other scalings, a Bluetooth microphone.
6. **Full mic chain:** done 2026-12-31, checked offline and on one headset and mic on the same USB device, see [[mic-dsp]]. Echo, DeepFilterNet3 or RNNoise "little", levelling, limiter, the `Mic:` command, and the popup controls. Afterwards levelling was raised to normal voice loudness, the full model got more time, and the popup got Listen; reinstalled on 2027-01-01, and the user found the loudness much better. Switching profiles from the popup works live, and the user found the voice good with all three effects on. Not measured: late blocks in live Windows audio, headset and mic on separate devices, long use, Bluetooth.
7. **Release:** built and installed on the test PC 2027-01-01, where the user found it working; not published. `build.ps1` makes the setup program (51 MB, 164 MB installed), with Start menu entry, icon, Set up button, update, clean uninstall and licence file, see [[architecture]]. The window of the release build appears after about 0.3 s. Checked without changing the PC: which devices the script accepts, the Set up button on screen, and that a failed restore stops the uninstall (with a small test setup). The setup program took over the engine installed by hand and attached one headset and one mic. Not tried: update from an installed release, uninstall, the notification icon.

Next step: publish 0.1.0 under GPL-3.0, once the user agrees. Update and uninstall still need a real test. Many devices already have a driver effect and are refused; supporting them is the largest known gap. Start the popup: `dotnet run --project src/Monoeq`. Tests: `dotnet run --project tests/Monoeq.Tests`, after `engine/build.ps1`. The SDK is in `%LOCALAPPDATA%\MonoClipBuild\dotnet`, not on the PATH. Ask the user before touching the audio devices or service.
