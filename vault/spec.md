---
description: User requirements for monoeq (2026-12-31).
---
# Spec

## Required
- Sits in the Windows audio path, so every app gets the processed sound without selecting anything special.
- **Microphone:** background noise reduction, automatic "mastering" (level, tone, limiting), and echo cancelling so that headset audio picked up by the mic is not sent to Discord.
- **Headset:** equalizer.
- One set of settings for the mic and one for the headset. Profiles were dropped on 2027-01-01.
- Import common equalizer formats, including Equalizer APO files, and export the equalizer.
- Runs from config. The app need not be open; a MonoClip-style mini window is opened to change something, and stays until it is closed.
- Minimal, black and white, unobtrusive, very light but effective. Probably no tray icon.
- Reusing Equalizer APO code is fine where its licence allows it.

## Out of scope unless asked
Accounts, telemetry, cloud, a mixer or audio routing, a full Equalizer APO editor, a virtual audio device.
