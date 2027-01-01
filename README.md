<img src="src/Monoeq/monoeq.png" width="72" alt="">

# monoeq

Better microphone and headset sound for Windows 11. It works inside Windows audio, so every app gets it without choosing anything. No tray icon, no account, no telemetry.

- **Microphone:** noise reduction, echo cancelling, even volume and an equalizer
- **Headset:** an equalizer with templates, import and export (Equalizer APO, REW, AutoEq and GraphicEQ text files)

## Install
1. Run the setup program from [Releases](https://github.com/Fridoodle/monoeq/releases). It is not signed, so Windows may warn first.
2. Open monoeq, choose your microphone and headset, and click **Set up**. Sound stops for a few seconds.

You can close the window afterwards. The sound settings stay active.

## Good to know
- Setting up lets Windows load audio effects that are not signed by Microsoft. A few apps with copy protection may refuse to play because of this. Uninstalling undoes it.
- Devices whose driver already has its own sound effect cannot be used yet.

## Build
Needs the .NET 10 SDK, Inno Setup 6 and the tools listed in [engine/README.md](engine/README.md).

```powershell
.\engine\build.ps1
.\build.ps1
```

## License
GPL-3.0, see [LICENSE](LICENSE). The audio engine is a modified version of Equalizer APO. Its credits and changes are in [engine/README.md](engine/README.md).
