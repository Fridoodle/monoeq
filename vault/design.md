---
description: MonoClip look, and how the monoeq popup is laid out and behaves.
---
# Design

Source: [Fridoodle/monoclip](https://github.com/Fridoodle/monoclip), `main`, GPL-2.0-or-later, `src/MonoClip.Windows/UI/`. Read files with `gh api repos/Fridoodle/monoclip/contents/<path> -H "Accept: application/vnd.github.raw"`.

## Look (`Look` in `SettingsBlocks.cs`)
- RGB greys: page 14, card 27, field 40, line 52, text 238, muted 150, off 72. No accent colour.
- Segoe UI 9, Segoe UI Semibold for headings, Segoe Fluent Icons.
- Popup 360 px wide, rows 38, radius 6, gap 6, section gap 16, padding 14.
- Borderless, topmost, rounded, no taskbar button, above the taskbar at the right. Changes apply by themselves. Clicking elsewhere closes it.

## Popup
Built in milestone 5 in `src/Monoeq/UI`, with controls ported from MonoClip. The layout was chosen during the work and is not a user decision.
- **Home:** for headset and microphone each a profile, an On switch, Details and Import; the microphone also has a level bar. A line below says why the engine is not active or the profile not usable.
- **Details:** device, profile, name with Rename and Delete, the EQ curve as heard, the preamp and the automatic cut. Delete uses the recycle bin.
- **On, not Bypass:** in the live test the user had switched Bypass on and heard no effect. The switch is now positive and a line says when a side is off. The code and `config.txt` still say bypass.
- **Listen** on the home page plays the microphone on the headset, as apps hear it, until it is switched off or the popup closes. With Remove echo on, the voice sounds a little weaker there than for others (2 dB in a test), because its own playback counts as echo.
- **Remove noise, Remove echo, Even volume** (in the config: Noise, Echo, Level) are on the microphone's details page and stored in its profile. Without a profile, the first change creates one named "Voice".
- **No delay:** changes are written at once, not after 500 ms as in MonoClip, because the engine reloads within 10 ms.
- **One headset and one mic.** Choosing another device moves the profile to it.
- **Engine check:** it reads the registry only (`EngineCheck.cs`). It cannot see whether `audiodg.exe` really loaded the engine.
- **Level bar:** a microphone only reports a level while something records it, so the popup records while its home page is open. Not on Bluetooth, where that would switch the headset to call quality.
- **Drop-down lists** are menus drawn by `MonoComboBox`, because Windows' own list cannot be rounded and ran out of the popup.
- **Trap:** setting `ItemHeight` on a combo box before it has a window makes WinForms create that window early. That cost 0.7 s at start.

[monoshare](https://github.com/Fridoodle/monoshare) is the model for an app without a window or tray icon. Its `Notification.cs` shows Windows notifications.
