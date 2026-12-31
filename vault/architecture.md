---
description: Components, signal chains and config layout. The engine and popup model are decided; the rest is proposed.
---
# Architecture

```
headset:  apps -> monoeq engine: EQ + safe preamp -> reference tap -> headset
mic:      mic  -> monoeq engine: high-pass -> echo -> noise -> level -> limiter -> apps
popup:    monoeq.exe -> writes config files -> exits when closed
```

| Part | Tech | Job |
|---|---|---|
| Engine | C++, trimmed unsigned fork of Equalizer APO | APO loaded by Windows into `audiodg.exe`; EQ and config reload |
| DSP | Rust static library with a C interface, linked into the engine | Echo cancelling, noise reduction, levelling, limiter |
| `monoeq.exe` | C# .NET 10 WinForms, MonoClip controls | Popup, profiles, import, config writer. Also `--install` and `--uninstall`, elevated |

Decided: unsigned fork, Equalizer APO stays invisible, popup opened from the Start menu, no background process.

## Fork
Built in `engine/`, output `monoeq-engine.dll`. The name `monoeq.dll` stays free for the .NET program. What was kept, dropped and fixed: `engine/README.md`.
- **Smaller than first proposed:** the expression parser went too, because monoeq writes plain filter lines. With it went `Copy`, `Delay`, `Convolution` files and IIR filters, so the importer must report those lines as unsupported. Upstream has them if they are needed later.
- **No foreign code:** the config can no longer load DLLs, because VST hosting is gone.
- **Known limit, from upstream:** `GraphicEQ` allocates memory in the process callback if the very first block is not the announced size (seen with merged Bluetooth devices).

Install and coexistence, proposed for milestone 3:
- **Install:** `monoeq.exe --install` registers the DLL, attaches it to the chosen devices, saves the previous values and restarts audio. `--uninstall` restores them.
- **Own identity:** class ids and registry key are done; the install folder comes with the installer. Never reuse Equalizer APO's.
- **Coexistence:** a device holds only one such APO per slot. If official Equalizer APO is on a device, say so and ask before replacing it. Both products need `DisableProtectedAudioDG=1`, so uninstall must not remove it while the other is installed.
- **Hidden:** the app never mentions Equalizer APO. Keep the copyright headers, mark changed files, and ship the licence file with the GPL text and a source link.
- **Unsigned:** needs `DisableProtectedAudioDG=1`. Accepted, see [[decisions]]. Tell users about the DRM side effect at install.

## Config layout (proposed)
- `%ProgramData%\monoeq\config.txt`: generated, the file name the engine expects; one `Device:` block per device, including the chosen profiles.
- `%ProgramData%\monoeq\mic\<name>.txt`, `headset\<name>.txt`: one profile each, in Equalizer APO syntax. The files are the storage, so there is no second format.
- The mic chain gets its own config command for the DSP settings.
- Write to a temporary file outside the watched folder and move it in, so the watcher never reads half a file.

## Echo cancelling
The canceller must know what the headset plays. The engine runs on both devices, so the headset instance can pass its final output to the mic instance through memory in the DLL.
- **Unproven:** needs both instances in the same `audiodg.exe` process. Test this before building on it.
- Fallback: a worker thread opens a WASAPI loopback stream on the headset. Windows 11 also offers a reference stream to echo cancelling APOs (`IApoAcousticEchoCancellation2`).
- Headset and mic can have different clocks and block sizes. Use a ring buffer and let AEC3 estimate the delay.
- When nothing plays or no reference arrives, the stage must pass audio through.
