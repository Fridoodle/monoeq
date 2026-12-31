---
description: Unsettled points. Move answers to decisions and delete them here.
---
# Open questions

## Blocker: engine without the DRM side effect
The user wants no DRM risk. Equalizer APO needs `DisableProtectedAudioDG=1`, with or without a fork, so the planned engine breaks that requirement. Options:
- **Accept after testing:** play the DRM apps the user has with the setting on. Upstream warns about it, but the reports found are from 2016.
- **Signed DLL:** have an own APO signed so that Windows loads it with the check on. Exact signature needed is not verified. Costs money and paperwork.
- **Signed virtual device:** for example [Virtual Audio Driver](https://github.com/VirtualDrivers/Virtual-Audio-Driver) (MIT), reported as SignPath-signed. Keeps the check on, but needs a small background process, adds delay, and apps must use the virtual device. Its fitness as a cable and DRM playback through it are not verified.

## For the user
1. Licence of the repo. Recommended: GPL-3.0. The engine is GPL-2.0-or-later, and RNNoise's plugin and the DPDFNet2 plugin are GPL-3.0, so a build containing them must be GPL-3.0.

## For a test
1. Do the headset and mic instances share one `audiodg.exe` process?
2. Which noise reduction wins the test in [[mic-dsp]]?
3. Does AEC3 stay stable when headset and mic use different clocks?
4. Do the user's DRM apps play with `DisableProtectedAudioDG=1` on current Windows 11?
