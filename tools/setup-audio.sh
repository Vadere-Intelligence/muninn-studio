#!/usr/bin/env bash
# Installs the optional audio parts of Muninn into $MUNINN_TOOLS (default ~/projects/photostory-tools):
#   piper/      Piper TTS 2023.11.14-2 (MIT) and the Spanish (Spain) voices es_ES-davefx-medium (CC0) and es_ES-sharvard-medium (CC BY 3.0)
#   whisper/    whisper.cpp (MIT) built for the CPU and the multilingual "small" model (MIT); WHISPER_MODEL=medium adds the better one
#   models/     rnnoise-bd.rnnn, the RNNoise model for ffmpeg's arnndn filter (models of rnnoise-nu: no copyright)
# The sound library is separate: tools/setup-audio-library.sh. Everything is optional and idempotent. Needs: curl, tar, cmake, a C++ compiler.
set -euo pipefail

ROOT="${MUNINN_TOOLS:-$HOME/projects/photostory-tools}"
WORK="$ROOT/dl/audio"
mkdir -p "$ROOT/piper" "$ROOT/whisper" "$ROOT/models" "$WORK"
HF=https://huggingface.co

echo "== Piper =="
if [ ! -x "$ROOT/piper/piper/piper" ]; then
  curl -fL -o "$WORK/piper.tgz" https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_linux_x86_64.tar.gz
  tar xzf "$WORK/piper.tgz" -C "$ROOT/piper"
fi
# The voices are pinned to v1.0.0 of rhasspy/piper-voices: newer ones need Piper 1.5 (a different runtime).
for voice in davefx sharvard; do
  for ext in onnx onnx.json; do
    file="$ROOT/piper/es_ES-$voice-medium.$ext"
    [ -s "$file" ] || curl -fL -o "$file" "$HF/rhasspy/piper-voices/resolve/v1.0.0/es/es_ES/$voice/medium/es_ES-$voice-medium.$ext"
  done
done

echo "== whisper.cpp =="
if [ ! -x "$ROOT/whisper/whisper-cli" ]; then
  mkdir -p "$WORK/whisper-src"
  curl -fL -o "$WORK/whisper.tgz" https://github.com/ggml-org/whisper.cpp/archive/refs/tags/v1.8.2.tar.gz
  tar xzf "$WORK/whisper.tgz" -C "$WORK/whisper-src" --strip-components=1
  cmake -S "$WORK/whisper-src" -B "$WORK/whisper-src/build" -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DWHISPER_BUILD_TESTS=OFF >/dev/null
  cmake --build "$WORK/whisper-src/build" -j"$(nproc)" --target whisper-cli
  cp "$WORK/whisper-src/build/bin/whisper-cli" "$ROOT/whisper/"
fi
for model in small ${WHISPER_MODEL:-}; do
  [ -s "$ROOT/whisper/ggml-$model.bin" ] || curl -fL -o "$ROOT/whisper/ggml-$model.bin" "$HF/ggerganov/whisper.cpp/resolve/main/ggml-$model.bin"
done

echo "== RNNoise model =="
[ -s "$ROOT/models/rnnoise-bd.rnnn" ] || curl -fL -o "$ROOT/models/rnnoise-bd.rnnn" https://raw.githubusercontent.com/GregorR/rnnoise-models/master/beguiling-drafter-2018-08-30/bd.rnnn

rm -rf "$WORK"
echo "Done. Piper voices: $(ls "$ROOT"/piper/*.onnx | wc -l), whisper models: $(ls "$ROOT"/whisper/ggml-*.bin | wc -l)."
