---
description: Unsettled points. Move answers to decisions and delete them here.
---
# Open questions

## For the user
1. Licence of the repo. Recommended: GPL-3.0. The engine is GPL-2.0-or-later, and DeepFilterNet (MIT or Apache-2.0) and RNNoise (BSD-3-Clause) are permissive, so the noise models do not force GPL-3.0.

## For a test
1. How much echo does AEC3 remove on a mic that audibly picks up the headset? The data path works, see [[architecture]].
2. Does DeepFilterNet3 run without dropouts inside the audio engine on a busy PC? See [[mic-dsp]].
3. Does AEC3 stay stable when headset and mic use different clocks?
4. Do other DRM apps still play? Only Spotify is tested: it plays with the engine attached.
5. Does the mode slot (6) give the mic one shared engine instance instead of one per app?
