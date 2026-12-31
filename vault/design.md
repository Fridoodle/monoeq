---
description: MonoClip look, and how the monoeq popup is laid out and behaves.
---
# Design

Source: [Fridoodle/monoclip](https://github.com/Fridoodle/monoclip), `main`, GPL-2.0-or-later, `src/MonoClip.Windows/UI/`. Read files with `gh api repos/Fridoodle/monoclip/contents/<path> -H "Accept: application/vnd.github.raw"`.

## Look (`Look` in `SettingsBlocks.cs`)
- RGB greys: page 14, card 27, field 40, line 52, text 238, muted 150, off 72. No accent colour.
- Segoe UI 9, Segoe UI Semibold for headings, Segoe Fluent Icons.
- Popup 360 px wide, rows 38, radius 6, gap 6, section gap 16, padding 14.
- Borderless, rounded, first shown above the taskbar at the right. Changes apply by themselves. Unlike MonoClip: movable, with an X and a taskbar button, not topmost, and a click elsewhere does not close it.

## Popup
Built in `src/Monoeq/UI`, with controls ported from MonoClip. Reworked on 2027-01-01 at the user's request; the exact layout was chosen during the work.
- **One page:** tabs Microphone and Headset. Each has the device, the sound, the EQ curve and an On switch; the microphone also has the level with a headphones icon for Listen beside it, a noise slider (Off, Light, Full), echo and volume. A line under the tabs says why the engine is not active or the settings not usable.
- **Import and export:** a small icon at the bottom left of the curve opens a menu with both. Import replaces only the equalizer and lists left-out lines; the other microphone settings stay. Export writes the equalizer without the automatic cut.
- **Sound:** templates in `Sound.cs`: Studio, Clear, Warm and Flat for the microphone; Flat, More bass, Clear speech and Soft for the headset. Each is three filters (bass shelf, middle bell, treble shelf), which are the three dots. The values were chosen by rule of thumb and nobody has listened to them yet.
- **Dots:** moving one turns the template into "Custom", which stays in the list until the window closes. Written every 100 ms while dragging. Double-click sets a dot to 0 dB; space and the arrow keys work too. The curve does not include the automatic cut, or it would sink while a dot is pulled up.
- **Other equalizers** (imported or edited by hand) show as "Imported" without dots. Choosing a template then makes a new file and leaves the old one alone.
- **First start:** a microphone without settings gets full noise reduction, echo, even volume and Studio, and this is written at once. The headset starts flat.
- **On at every start:** opening the window switches both sides on again, also when they were switched off before.
- **Closing** shows a Windows notification that monoeq is still running in the background, unless neither side is active. The process itself ends. `Notification.cs` needs the Windows SDK projection, which adds 25 MB to the program folder.
- **Icon:** a black rounded tile with a white curve and three dots, like the EQ view. Made by `tools/make-icon.py`.
- **Set up** button under the warning line, only when the engine needs it, see [[architecture]].
- **Position** is not remembered after closing. A second start brings the open window to the front.
- **On, not Bypass:** in the live test the user had switched Bypass on and heard no effect. The switch is now positive and a line says when a side is off. The code and `config.txt` still say bypass.
- **Listen** plays the microphone on the headset, as apps hear it, until it is switched off or the window closes. Echo cancelling is paused meanwhile, because the voice's own playback counts as echo; the switch and the settings file keep their value, only `config.txt` changes. Every start writes `config.txt` again, in case the window was killed while listening.
- **Remove noise, Remove echo, Even volume** (in the config: Noise, Echo, Level) are stored in the microphone's settings file.
- **No delay:** changes are written at once, not after 500 ms as in MonoClip, because the engine reloads within 10 ms.
- **One headset and one mic.** Choosing another device moves the settings to it. The user sees no profiles; `Store.cs` still keeps one text file per side ("Voice", "Music") and calls it a profile.
- **Engine check:** it reads the registry only (`EngineCheck.cs`). It cannot see whether `audiodg.exe` really loaded the engine.
- **Level bar:** a microphone only reports a level while something records it, so the popup records while the Microphone tab is on screen and not minimized. Not on Bluetooth, where that would switch the headset to call quality.
- **Drop-down lists** are menus drawn by `MonoComboBox`, because Windows' own list cannot be rounded and ran out of the popup.
- **Trap:** setting `ItemHeight` on a combo box before it has a window makes WinForms create that window early. That cost 0.7 s at start.

[monoshare](https://github.com/Fridoodle/monoshare) is the model for an app without a window or tray icon. Its `Notification.cs` shows Windows notifications.
