---
description: Unsettled points. Move answers to decisions and delete them here.
---
# Open questions

## For the user
1. Licence of the repo. Recommended: GPL-3.0. The engine is GPL-2.0-or-later, and two linked Rust packages (`prost`) are Apache-2.0 only, so the built program can only be shipped under GPL-3.0. Settle this before publishing a release.

## For a test
1. Does DeepFilterNet3 run without late blocks inside the audio engine on a busy PC? See [[mic-dsp]].
2. Does AEC3 stay stable when headset and mic use different clocks? Offline yes, at 100 ppm.
3. Do other DRM apps still play? Only Spotify is tested: it plays with the engine attached.
