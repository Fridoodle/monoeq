# monoeq engine

The audio processing object that Windows loads into `audiodg.exe`. It is a trimmed fork of
[Equalizer APO](https://sourceforge.net/projects/equalizerapo/) by Jonas Thedering and others, licensed
GPL-2.0-or-later (`License.txt`). Source: `https://git.code.sf.net/p/equalizerapo/code`, commit
`bbfcc3e5024cbb9d61ba75fc88d78605cc4c9687`. `libHybridConv` is by Christian Borss, LGPL-2.0-or-later.
FFTW 3.3.10 is downloaded at build time and linked in, GPL-2.0-or-later.

## Build and test
Needs the Visual Studio 2022 Build Tools with C++ and CMake. Nothing is installed or registered.

```powershell
powershell -ExecutionPolicy Bypass -File engine\build.ps1
```

This builds `build\monoeq-engine.dll` and runs `Benchmark`, which checks filters, config selection, profile
switching and the DLL offline. The first build takes a few minutes because of FFTW, later ones under one.

## Install and restore
From an elevated PowerShell. Both restart Windows audio. The ids are the subkey names under
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render` and `\Capture`.

```powershell
.\engine\install.ps1 -Headset '{id}' -Mic '{id}'
.\engine\install.ps1 -Restore
```

Install backs up every device value it changes in `HKLM\SOFTWARE\monoeq\Backup`, copies the DLL to
`%ProgramFiles%\monoeq`, and sets `DisableProtectedAudioDG=1`. Restore puts all of that back and keeps
`%ProgramData%\monoeq`. A device that already has an effect attached is refused. `-Trace` turns on the engine log,
`C:\Windows\ServiceProfiles\LocalService\AppData\Local\Temp\monoeq.log`.

## Commands it understands
`Device`, `Include`, `Stage`, `Channel`, `Preamp`, `Filter` (without `IIR`) and `GraphicEQ`. Others are ignored.

## Changes from upstream (2026-12-31)
- Own class ids, registry key (`HKLM\SOFTWARE\monoeq`), log file, names and version resource.
- Removed: Qt programs, setup, Voicemeeter, 32-bit and ARM64, VST hosting, expressions and `If`, `Copy`, `Delay`,
  `Convolution` from files, IIR filters, loudness correction, the device test pipe. This drops muParserX, libsndfile
  and TCLAP.
- A missing config path loads an empty configuration. Upstream leaves none, and the process callback then uses a null
  pointer.
- The config watcher stops with a log entry if the folder cannot be watched, instead of reloading repeatedly.
- `EnableTrace` may be absent and then means off. Fixed a wrong format argument and a mismatched `delete`.
- Filters at or above half the sample rate are moved just below it. Upstream they are unstable, for example on
  Bluetooth hands-free at 16 kHz.
- The log also shows the process id.
- CMake build with the static C++ runtime. `Benchmark` is rewritten as a self-check.
