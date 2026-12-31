---
description: Components, signal chains and config layout. The popup model is decided. The engine is blocked by the DRM question.
---
# Architecture

```
headset:  apps -> monoeq engine: EQ + safe preamp -> reference tap -> headset
mic:      mic  -> monoeq engine: high-pass -> echo -> noise -> level -> limiter -> apps
popup:    monoeq.exe -> writes config files -> exits when closed
```

| Part | Tech | Job |
|---|---|---|
| Engine | Unmodified Equalizer APO DLL | Loaded by Windows into `audiodg.exe`; EQ, config reload, plugin host |
| DSP | Rust, 64-bit VST2 DLL | Echo cancelling, noise reduction, levelling, limiter |
| `monoeq.exe` | C# .NET 10 WinForms, MonoClip controls | Popup, profiles, import, config writer. Also `--install` and `--uninstall`, elevated |

Decided: no fork, Equalizer APO stays invisible, no DRM risk, popup opened from the Start menu, no background process.

## Engine package (proposed)
- **Ship:** only the unmodified `EqualizerAPO.dll` of the official release and the DLLs it needs, plus our DSP. No Qt editor, device selector, update checker, Voicemeeter client, sample files or Start menu entries.
- **Replace:** `monoeq.exe --install` does what the official setup and device selector do: register the DLL, attach it to the chosen devices, save the previous values, restart audio. `--uninstall` restores them. Logic to port: `DeviceAPOInfo.cpp` (GPL-2.0-or-later).
- **Hidden:** the app never mentions Equalizer APO. The licence file must still name it, include the GPL text and offer its source.
- **Existing install:** an unmodified DLL uses the same registry key and CLSIDs as an official install, so both cannot exist side by side. Detect one and ask before touching it.
- **Blocker:** this DLL needs `DisableProtectedAudioDG=1`. See [[open-questions]].

## Config layout (proposed)
- `%ProgramData%\monoeq\config.txt`: generated, the file name the engine expects; one `Device:` block per device, including the chosen profiles.
- `%ProgramData%\monoeq\mic\<name>.txt`, `headset\<name>.txt`: one profile each, in Equalizer APO syntax. The files are the storage, so there is no second format.
- The DSP settings are named parameters on its `VSTPlugin:` line.
- The engine reads its config folder from `ConfigPath` in `HKLM\SOFTWARE\EqualizerAPO`.
- Write to a temporary file outside the watched folder and move it in, so the watcher never reads half a file.

## Echo cancelling
The canceller must know what the headset plays. Load the DSP on both devices, last on the headset, so the headset instance can pass its input to the mic instance through memory in the DLL.
- **Unproven:** needs both instances in the same `audiodg.exe` process. Test this before building on it.
- Fallback: a worker thread opens a WASAPI loopback stream on the headset. Windows 11 also offers a reference stream to echo cancelling APOs (`IApoAcousticEchoCancellation2`).
- Headset and mic can have different clocks and block sizes. Use a ring buffer and let AEC3 estimate the delay.
- When nothing plays or no reference arrives, the stage must pass audio through.
