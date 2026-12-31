---
description: Components, signal chains and config layout. The engine and popup model are decided; the rest is proposed.
---
# Architecture

```
headset:  apps -> monoeq engine: EQ + safe preamp -> reference tap -> headset
mic:      mic  -> monoeq engine: high-pass -> echo -> noise -> EQ -> level -> limiter -> apps
popup:    monoeq.exe -> writes config files -> exits when closed
```

| Part | Tech | Job |
|---|---|---|
| Engine | C++, trimmed unsigned fork of Equalizer APO | APO loaded by Windows into `audiodg.exe`; EQ and config reload |
| DSP | Rust static library with a C interface, linked into the engine | Echo cancelling, noise reduction, levelling, limiter |
| `monoeq.exe` | C# .NET 10 WinForms, MonoClip controls | Popup, import, config writer. Runs `install.ps1` elevated for its Set up button |

Decided: unsigned fork, Equalizer APO stays invisible, popup opened from the Start menu, no background process.

## Fork
Built in `engine/`, output `monoeq-engine.dll`. The name `monoeq.dll` stays free for the .NET program. What was kept, dropped and fixed: `engine/README.md`.
- **Smaller than first proposed:** the expression parser went too, because monoeq writes plain filter lines. With it went `Copy`, `Delay`, `Convolution` files and IIR filters, so the importer must report those lines as unsupported. Upstream has them if they are needed later.
- **No foreign code:** the config can no longer load DLLs, because VST hosting is gone.
- **Known limit, from upstream:** `GraphicEQ` allocates memory in the process callback if the very first block is not the announced size (seen with merged Bluetooth devices).

## Mic chain in the engine
Built in `engine/dsp` (Rust) and called by `FilterEngine`. Chosen during milestone 6, not user decisions.
- **Two halves:** `front` (high-pass, echo, noise) and `back` (level, limiter) run around the profile's EQ. They belong to the engine instance, not to one loaded configuration, so a profile switch keeps the loaded model and the learned level.
- **Worker thread:** `front` runs on its own thread at high priority; the callback only copies samples. It has 10 ms per block, or 20 ms with the full noise model, which adds as much delay.
- **Late blocks:** the callback plays the unprocessed sound with the same delay instead, and hides the jump. The same happens while a model loads and after a panic. Noise is then heard, but the voice never stops.
- **Loading:** starts with the first sound, on another thread. One loaded DeepFilterNet3 stays in memory for the next recording, until Windows ends `audiodg.exe`. The DLL then stays loaded too.
- **Rates:** everything from 8 to 384 kHz with whole 10 ms frames is converted to 48 kHz and back. Others, such as 22.05 kHz, pass through; only the engine log says so.
- **Mono:** with noise or echo on, all channels carry the average of the microphone's channels.
- **Reference:** the first headset stream that plays claims it; another takes over after about 1 s of silence from the first.
- **Delay is not reported** to Windows through `GetLatency`.

## Install and coexistence
Proven on real devices with `engine/install.ps1` (2026-12-31); restore left no difference in the values it covers. The release ships and runs the same script, see [[#Release]].
- **Slots:** headset in the endpoint slot (7), or the mode slot (6) for combined Bluetooth devices, which is untested. Mic in the stream slot (5); `install.ps1` now uses the mode slot (6) by default, which works on one USB mic. Restoring from it was exact too: only two time values that Windows updates itself differed (2027-01-01).
- **Mic effect pack:** Windows 11 can put its own effect pack, such as Voice Clarity, on a microphone. The engine is then never loaded, without any error. The installer therefore also selects "Device Default Effects", stored in the device's `Properties` key, and restores the old choice. Turning enhancements on is not enough.
- **User can undo it:** choosing another entry under "Audio enhancements" in Windows Settings switches the mic engine off, so the engine check in the popup looks for this.
- **Not handled yet:** devices that already have a driver effect, and devices without `FxProperties`. Both are left out, and the popup says why. On the test PC that is 3 of 5 active devices, so it is common.
- **Start it outside packaged apps:** the elevated script got "access denied" on `HKLM\SOFTWARE` when started from the Claude app's own shell, and worked from a normal terminal. Cause not confirmed.
- **Coexistence:** a device holds only one such APO per slot. If official Equalizer APO is on a device, say so and ask before replacing it. Both products need `DisableProtectedAudioDG=1`, so uninstall must not remove it while the other is installed.
- **Hidden:** the app never mentions Equalizer APO. Keep the copyright headers, mark changed files, and ship the licence file with the GPL text and a source link.
- **Unsigned:** needs `DisableProtectedAudioDG=1`. Accepted, see [[decisions]]. Tell users about the DRM side effect at install.

## Release
Chosen during milestone 7, not user decisions. `build.ps1` in the repo root makes `dist\monoeq-<version>-setup.exe` with Inno Setup.
- **The setup program only copies files.** The engine is attached by the Set up button in the popup, because the user picks the devices there. The button shows whenever `EngineCheck` finds a problem on a connected device, so it also repairs. It explains the audio restart and the copy protection side effect first.
- **`install.ps1`, not C#:** the proven script ships as it is. The popup cannot read an elevated process, so the script leaves its warnings in `setup-messages.txt` in the program folder, which only administrators can write.
- **Update:** Windows audio locks the DLL. The setup program restores the devices, replaces the files and attaches the same devices again. This also takes over an engine installed by hand from the repo.
- **Uninstall:** restores the devices first. If that fails, nothing is removed. It asks whether to delete the settings; the default is no.
- **.NET is included**, so nothing else has to be installed.
- **Licence:** some Rust packages are Apache-2.0 only, which GPL-2.0 does not allow in one binary, so the shipped files are under GPL-3.0. `LICENSE.txt` is put together at build time. Three packages ship no licence text and are only named.

## Config layout
Built in `src/Monoeq` (`Eq.cs` parses and calculates, `Store.cs` handles files), chosen during milestone 4 and not a user decision.
- `%ProgramData%\monoeq\config.txt`: generated, the file name the engine expects; one `Device:` block per device, by endpoint id. Comments in it hold the kind, the profile name and bypass, so there is no separate settings file.
- `mic\<name>.txt`, `headset\<name>.txt`: one profile each, in Equalizer APO syntax. The files are the storage, so there is no second format.
- **Copied, not included:** the checked lines of a profile are copied into `config.txt`. An edit made to a profile by hand is therefore checked too, but is only heard after the next write by monoeq.
- **Safe preamp:** the headset block starts with a cut that keeps the loudest point of the curve at 0 dB or below, on top of the preamp in the profile. The mic gets none, because it will have a limiter and may need gain.
- **Temporary file:** it must be in the watched folder. A file moved in from the user's Temp folder keeps its access rights, and the engine, running as LOCAL SERVICE, may not be able to read it. This was not tried. The cost is at most one extra reload.
- A `config.txt` without the header line of monoeq is never replaced.
- A missing or unusable profile passes sound through unchanged; `Store.Write` returns the reason, and the popup shows it.
- **Import refuses** files with conditions or several `Device:` or `Stage:` lines, because dropping those would change the sound. It lists every other unsupported line, including `Include:`; the popup shows that list.
- **Mic settings:** one line, `Mic: Noise off|light|full Echo off|on Level off|on`, in the mic profile. Both the app and the engine accept only this exact form. `Store.Write` adds it to every mic block, because it also switches the limiter on, and removes it from headset profiles.

## Echo cancelling
The canceller must know what the headset plays. The engine runs on both devices, so the headset instance can pass its final output to the mic instance through memory in the DLL.
- **Shared process: proven** (2026-12-31). Both instances ran in one `audiodg.exe`, and a test build passed the headset signal to the mic instance through a static ring buffer for 18 s without gaps.
- **Delay and clock:** headset at 48 kHz and mic at 44.1 kHz on one USB device. After resampling the echo sat at a constant 7.8 ms over 12 s, with no measurable drift. That includes a 40 ms read-ahead in the test, so it is not the real path delay. Separate devices are untested.
- **Reduction:** measured in milestone 6, see [[mic-dsp]]. The first try could not: the echo was about 70 dB below the headset signal, at the noise floor of the mic, even with an earcup held to it. A simple linear filter removed at most 2 dB. Repeat with AEC3 and louder playback or a mic that audibly picks up the headset.
- **One mic instance per app:** each recording stream gets its own engine instance in the stream slot. Two recording apps would run DeepFilterNet3 twice. In the mode slot (6) a second recording added no CPU use, so the apps share one instance (2026-12-31). Windows also creates short-lived probe instances that never process audio, so do not load models or claim the reference in the constructor.
- Fallback, not needed so far: a worker thread opens a WASAPI loopback stream on the headset. Windows 11 also offers a reference stream to echo cancelling APOs (`IApoAcousticEchoCancellation2`).
- Headset and mic can have different clocks and block sizes. Use a ring buffer and let AEC3 estimate the delay.
- When nothing plays or no reference arrives, the stage must pass audio through.
