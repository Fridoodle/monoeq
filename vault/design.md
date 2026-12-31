---
description: MonoClip look and the files to port for the monoeq popup.
---
# Design

Source: [Fridoodle/monoclip](https://github.com/Fridoodle/monoclip), `main`, GPL-2.0-or-later, `src/MonoClip.Windows/UI/`. Read files with `gh api repos/Fridoodle/monoclip/contents/<path> -H "Accept: application/vnd.github.raw"`.

## Look (`Look` in `SettingsBlocks.cs`)
- RGB greys: page 14, card 27, field 40, line 52, text 238, muted 150, off 72. No accent colour.
- Segoe UI 9, Segoe UI Semibold for headings, Segoe Fluent Icons.
- Popup 360 px wide, rows 38, radius 6, gap 6, section gap 16, padding 14.
- Borderless, topmost, rounded, no taskbar button, above the taskbar at the right. Changes apply by themselves after 500 ms. Clicking elsewhere closes it.

## Port
`SettingsBlocks`, `WindowChrome`, `MonoButton`, `MonoComboBox`, `MonoSlider`, `SettingsBinder`, `WheelToPage`; popup placement from `SettingsForm`; device list and level meter from `Capture/AudioDevices.cs`. Leave out capture, sharing, tray and sound effects.

## Popup (proposed)
- **Home:** mic profile, headset profile, one bypass toggle each, mic level meter, warning line when the engine is not active on a device.
- **Profile page:** mic has Noise, Echo and Level toggles; headset has the EQ curve, preamp and Import.

[monoshare](https://github.com/Fridoodle/monoshare) is the model for an app without a window or tray icon. Its `Notification.cs` shows Windows notifications.
