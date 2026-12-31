---
description: Facts about Equalizer APO, the upstream that monoeq forks, checked against its source (commit bbfcc3e) and wiki, with traps.
---
# Equalizer APO (fork base)

Source: `https://git.code.sf.net/p/equalizerapo/code` (branch `main`). Source headers say GPL-2.0-or-later. Current release: 1.4.2.

## Behaviour
- Watches the config folder and its subfolders. A file write or rename reloads the config with a 10 ms transition, so switching profiles needs no restart.
- The installer gives all users write access to `config`, so changing config there needs no admin rights.
- `InstallPath` and `ConfigPath` are in `HKLM\SOFTWARE\EqualizerAPO`. These keys and the config folder survive an uninstall; check that `EqualizerAPO.dll` exists before reporting it as installed.
- Devices are chosen in `DeviceSelector.exe` (GUI). It has no switch for selecting a given device.
- Build dependencies: libsndfile, FFTW, muParserX, TCLAP, Qt, NSIS. Dropping the GUI removes the last two.
- The installer sets `DisableProtectedAudioDG=1`, which turns off the signature check so its unsigned DLL can load. Its wiki warns that apps requiring a protected audio path may then stay silent. Applies to the unmodified release and to any unsigned fork.
- ASIO and WASAPI exclusive mode skip APOs. So does turning off audio enhancements for the device.
- Log: `C:\Windows\ServiceProfiles\LocalService\AppData\Local\Temp\EqualizerAPO.log`.

## Syntax
```
Device: <words that must all match name, connection or GUID>
Stage: capture
Include: file.txt
Preamp: -6 dB
Filter: ON PK Fc 1000 Hz Gain -3 dB Q 1.41
Filter: ON HPQ Fc 80 Hz Q 0.707
GraphicEQ: 20 -1.5; 100 0; 1000 2
VSTPlugin: Library name.dll ParamName 0.5
```
Relative `Include` paths start at the including file. Relative `Library` paths start at `VSTPlugins`.

## Traps
- An empty `Device:` line matches nothing: everything after it is ignored without an error.
- `Device:` applies until the next `Device:` or the end of the file. Unknown commands are ignored silently.
- Official builds host 64-bit VST2 only, not VST3.
- VST parameters are given by name with values from 0 to 1. If a plugin uses chunks, named parameters are ignored and only `ChunkData` counts.
- A config reload creates new plugin instances. Keep the loaded model outside the instance, or audio passes uncleaned after each change.
- A plugin crash is caught and the audio passes through unprocessed. The user would not notice, so monoeq has to surface it.
- Plugin files must be readable by LOCAL SERVICE.
