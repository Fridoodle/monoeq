---
description: Append-only log of settled choices, one dated line each, newest last.
---
# Decisions

- 2026-12-31: Project memory is plain Markdown in `vault/`, with an index and small notes. Why: agents load only what they need.
- 2026-12-31: The reply and code styles are one sentence each in `CLAUDE.md`, without loading the caveman or ponytail skills. Why: user's request, fewer tokens.
- 2026-12-31: Design follows MonoClip: minimal, black and white, popup only. Why: user's request.
- 2026-12-31: Echo cancelling is part of the mic chain. Why: user's request.
- 2026-12-31: The engine is a bundled, trimmed fork of Equalizer APO, not the separately installed official one. Why: user's choice; one installer and one brand. Accepted cost: monoeq maintains C++ engine code.
- 2026-12-31: The popup opens by starting monoeq from the Start menu. No tray icon, no hotkey, no background process. Why: user's choice.
- 2026-12-31: Echo cancelling targets headset sound that the mic hears. Why: the user confirmed that cause, not a routing fault.
- 2026-12-31: RNNoise, DPDFNet2 and DeepFilterNet3 all get a performance test before one is chosen. Why: user's request.
- 2026-12-31: No fork of Equalizer APO. Replaces the bundled fork decided earlier the same day. Why: user's choice after hearing of the DRM side effect. That side effect also exists without a fork, see [[open-questions]].
- 2026-12-31: The user of monoeq never sees Equalizer APO: no name, window or shortcut in the app. The GPL notice stays in the licence file. Why: user's request.
- 2026-12-31: Breaking DRM playback is not an acceptable side effect. Why: user's requirement.
- 2026-12-31: Ship only the parts that are needed, as light as possible. Why: user's request.
- 2026-12-31: Final engine choice: an unsigned, trimmed fork of Equalizer APO. Replaces "no fork" and "breaking DRM playback is not acceptable" from the same day. Pass condition: Spotify still plays on the user's PC. Why: user accepts the remaining DRM risk.
- 2026-12-31: The noise test also covers the official RNNoise 0.2 weights of 2025-01-30, full and little. Why: user's request to look for better RNNoise weights.
- 2026-12-31: DeepFilterNet3 is the noise reduction model. Why: user's choice after the blind listen, over DPDFNet2 and three RNNoise versions. Accepted cost: about 25 MB and more CPU than RNNoise.
- 2026-12-31: FastEnhancer Small (48 kHz) is the noise reduction model. Replaces DeepFilterNet3 from the same day. Why: user's choice after listening; it also has 9 ms less delay.
- 2026-12-31: Final noise reduction choice: DeepFilterNet3 as the main model and RNNoise 0.2 "little" as the light version, both in the program. Replaces FastEnhancer Small from the same day. Why: user's choice after seeing the CPU figures.
- 2026-12-31: The fork passes its condition: Spotify plays with the engine attached. Why: tested by the user on their PC.
- 2026-12-31: Controls in the popup have plain names that say what they do, not technical ones. Why: user's request.
- 2027-01-01: The popup can play the microphone on the headset. Why: user's request.
- 2027-01-01: The window can be moved, has a close button and does not close when the user clicks elsewhere. Replaces the click-elsewhere part of the MonoClip design. Why: user's request; there is no tray icon to get it back from.
- 2027-01-01: Microphone processing is on by default, with a template that makes cheap headset microphones sound more professional. Why: user's request.
- 2027-01-01: Basic settings (device, effects, sound) are on the first page; profiles are in an Advanced submenu. Listen sits beside the level. Why: user's request.
- 2027-01-01: The EQ can be set by dragging three dots, and has three basic templates. Why: user's request.
