# monoeq engine

The audio processing object that Windows loads into `audiodg.exe`. It is a trimmed fork of
[Equalizer APO](https://sourceforge.net/projects/equalizerapo/) by Jonas Thedering and others, licensed
GPL-2.0-or-later (`License.txt`). Source: `https://git.code.sf.net/p/equalizerapo/code`, commit
`bbfcc3e5024cbb9d61ba75fc88d78605cc4c9687`. `libHybridConv` is by Christian Borss, LGPL-2.0-or-later.
FFTW 3.3.10 is downloaded at build time and linked in, GPL-2.0-or-later.

`dsp/` is our own Rust library for the microphone, linked into the same DLL. It uses
[DeepFilterNet3](https://github.com/Rikorose/DeepFilterNet) (MIT or Apache-2.0),
[RNNoise 0.2 "little"](https://github.com/xiph/rnnoise) (BSD-3-Clause) and
[sonora](https://github.com/dignifiedquire/sonora) (BSD-3-Clause). `fetch.ps1` downloads the pinned sources of the
first two.

## Build and test
Needs the Visual Studio 2022 Build Tools with C++ and CMake, Rust 1.91 or later, and Git. Nothing is installed or registered.

```powershell
powershell -ExecutionPolicy Bypass -File engine\build.ps1
```

This builds `build\monoeq-engine.dll`, runs the tests of `dsp/`, and runs `Benchmark`, which checks filters, config
selection, profile switching, the microphone chain and the DLL offline. The first build takes several minutes because of
FFTW and the noise models.

## Install and restore
From an elevated PowerShell. Both restart Windows audio. The ids are the subkey names under
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render` and `\Capture`.

```powershell
.\engine\install.ps1 -Headset '{id}' -Mic '{id}'
.\engine\install.ps1 -Restore
```

Install backs up every device value it changes in `HKLM\SOFTWARE\monoeq\Backup`, copies the DLL to
`%ProgramFiles%\monoeq`, and sets `DisableProtectedAudioDG=1`. Restore puts all of that back and keeps
`%ProgramData%\monoeq`. Installing again restores the old devices first. One of the two ids can be left out. A device
that already has an effect attached is left out with a warning. The same script ships in the program folder, where the
DLL is already in place and warnings also go to `setup-messages.txt`. `-MicSlot` chooses
between the mode slot (6, default) and the stream slot (5). `-Trace` turns on the engine log,
`C:\Windows\ServiceProfiles\LocalService\AppData\Local\Temp\monoeq.log`.

## Commands it understands
`Device`, `Include`, `Stage`, `Channel`, `Preamp`, `Filter` (without `IIR`), `GraphicEQ` and `Mic`. Others are ignored.

`Mic: Noise off|light|full Echo off|on Level off|on` sets the microphone chain, always with all three words. The line
itself switches the limiter on; noise or echo also switch on a high-pass at 80 Hz. The profile's EQ runs after noise
reduction and before levelling. With noise or echo on, the microphone becomes mono. A headset ignores the line.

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
- The microphone chain, and the headset sound as its echo reference. Unused variants of the process functions are gone.
- CMake build with the static C++ runtime. `Benchmark` is rewritten as a self-check.
