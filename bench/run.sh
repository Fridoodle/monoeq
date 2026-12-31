#!/usr/bin/env bash
# Fetches the pinned sources, builds one exe per model, runs them one at a time.
set -euo pipefail
cd "$(dirname "$0")"
fetch() {
  [ -d "third_party/$1" ] || git clone "$2" "third_party/$1"
  git -C "third_party/$1" checkout -q "$3"
}
fetch dpdfnet2 https://github.com/ARareUsername/dpdfnet2-agc2-vst2 e6a87b3d22687f6d707bde8d4b01d20d884c3bd1
fetch deepfilternet https://github.com/Rikorose/DeepFilterNet 7b14b895fe7fc42cab72b4a4c1e49c982bd6404b
fetch rnnoise-xiph https://github.com/xiph/rnnoise 70f1d256acd4b34a572f999a05c87bf00b67730d
if [ ! -f third_party/rnnoise-xiph/src/rnnoise_data_little.c ]; then (
  cd third_party/rnnoise-xiph
  hash=$(tr -d '[:space:]' < model_version)
  curl -fsSo weights.tar.gz "https://media.xiph.org/rnnoise/models/rnnoise_data-$hash.tar.gz"
  echo "$hash  weights.tar.gz" | sha256sum -c
  tar xmf weights.tar.gz src
  rm weights.tar.gz
) fi
# get <file> <url> <sha256>
get() { [ -f "$1" ] || curl -fsSLo "$1" "$2"; echo "$3  $1" | sha256sum -c; }
mkdir -p third_party/fastenhancer third_party/onnxruntime
fe=https://github.com/aask1357/fastenhancer/releases/download/onnx-48khz-v1
get third_party/fastenhancer/fastenhancer_b.onnx $fe/fastenhancer_b.onnx 70e23bba3d41e80d30ebc5eba39d9df64f0e0315f31c772022bb17576c4d96bf
get third_party/fastenhancer/fastenhancer_s.onnx $fe/fastenhancer_s.onnx f04ece2beed330da367264c54cedded62f65a117fbde5c005d3a88fc796d0ba3
get third_party/fastenhancer/fastenhancer_m.onnx $fe/fastenhancer_m.onnx c7da800810b583f4734d757c6e14d235f3eec81476121b595743e5866b66efa2
if [ ! -f third_party/onnxruntime/onnxruntime.dll ]; then
  zip=third_party/onnxruntime/onnxruntime.zip
  get $zip https://github.com/microsoft/onnxruntime/releases/download/v1.32.0/onnxruntime-win-x64-1.32.0.zip aaa1d04fcf86bd31e84b90bc0cbde80e632bd0720dcc5d8ba05c4fe45c09d127
  unzip -qoj $zip '*/lib/onnxruntime.dll' '*/LICENSE' '*/ThirdPartyNotices.txt' -d third_party/onnxruntime
  rm $zip
fi
models="none rnnoise rnnoise2 rnnoise2_little dpdfnet2 dfn3 fastenhancer"
mkdir -p out/bin
cargo test --release
# Build at the same time in separate folders; measure one at a time afterwards.
pids=()
for m in $models; do
  args=(--release --target-dir "target/$m")
  [ $m = none ] || args+=(--features $m)
  cargo build "${args[@]}" & pids+=($!)
done
for p in "${pids[@]}"; do wait "$p"; done
for m in $models; do cp target/$m/release/bench.exe out/bin/$m.exe; done
measure() { # <exe> <label>
  echo "== $2: exe $(stat -c %s "out/bin/$1.exe") bytes"
  "out/bin/$1.exe" "$2"
  "out/bin/$1.exe" "$2" live
}
for m in $models; do
  # One program for all FastEnhancer sizes. It also needs onnxruntime.dll and the model file.
  if [ $m = fastenhancer ]; then for s in b s m; do measure $m fastenhancer_$s; done; else measure $m $m; fi
done | tee out/results.txt

# Listening set with readable names.
rm -rf out/listen && mkdir -p out/listen
for wav in out/wav/*.wav; do
  file=$(basename "$wav" .wav)
  case ${file#*_} in
    none) name=original ;;
    rnnoise) name=RNNoise-old ;;
    rnnoise2) name=RNNoise-new ;;
    rnnoise2_little) name=RNNoise-new-little ;;
    dpdfnet2) name=DPDFNet2 ;;
    dfn3) name=DeepFilterNet3 ;;
    fastenhancer_b) name=FastEnhancer-Base ;;
    fastenhancer_s) name=FastEnhancer-Small ;;
    fastenhancer_m) name=FastEnhancer-Medium ;;
    *) continue ;;
  esac
  cp "$wav" "out/listen/${file%%_*}_$name.wav"
done
