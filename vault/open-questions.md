---
description: Unsettled points. Move answers to decisions and delete them here.
---
# Open questions

## For the user
1. Licence of the repo. Recommended: GPL-3.0. The engine is GPL-2.0-or-later, and DeepFilterNet (MIT or Apache-2.0) and RNNoise (BSD-3-Clause) are permissive, so the noise models do not force GPL-3.0.

## For a test
1. Do the headset and mic instances share one `audiodg.exe` process?
2. Does DeepFilterNet3 run without dropouts inside the audio engine on a busy PC? See [[mic-dsp]].
3. Does AEC3 stay stable when headset and mic use different clocks?
4. Does Spotify still play with the fork attached to the headset? It passed with only `DisableProtectedAudioDG=1` set (2026-12-31, reported by the user). Other DRM apps are untested.
