#!/usr/bin/env bash
# Supported systems: Linux x86_64 only (it downloads the Linux Piper binary and uses nproc); it exits with a message elsewhere.
# Every download is pinned to an immutable revision and checked against a SHA-256 sum before use.
# Installs the optional audio parts of Muninn into $MUNINN_TOOLS (default: the "tools" folder of Muninn's data folder, see tools/paths.sh):
#   piper/      Piper TTS 2023.11.14-2 (MIT) and the Spanish (Spain) voices es_ES-davefx-medium (CC0) and es_ES-sharvard-medium (CC BY 3.0)
#   whisper/    whisper.cpp (MIT) built for the CPU and the multilingual "small" model (MIT); WHISPER_MODEL=medium adds the better one
#   models/     rnnoise-bd.rnnn, the RNNoise model for ffmpeg's arnndn filter (models of rnnoise-nu: no copyright)
# The sound library is separate: tools/setup-audio-library.sh. Everything is optional and idempotent. Needs: curl, tar, cmake, a C++ compiler.
set -euo pipefail
. "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/paths.sh"

if [ "$(uname -s)" != "Linux" ] || [ "$(uname -m)" != "x86_64" ]; then
  echo "tools/setup-audio.sh supports Linux x86_64 only (found $(uname -s) $(uname -m)): it downloads the Linux Piper binary." >&2
  exit 1
fi

ROOT="$(muninn_tools_dir)"
WORK="$ROOT/dl/audio"
mkdir -p "$ROOT/piper" "$ROOT/whisper" "$ROOT/models" "$WORK"
HF=https://huggingface.co
PIPER_VOICES_REV=375a0fe641dea077c2a47b4e9a056d6da521eed3 # rhasspy/piper-voices, tag v1.0.0
WHISPER_MODELS_REV=5359861c739e955e79d9a303bcbc70fb988958b1 # ggerganov/whisper.cpp on Hugging Face
RNNOISE_MODELS_REV=3eee541a283fd3b8f81b85b1748e3b9ccbefa04d # GregorR/rnnoise-models

# fetch URL DEST SHA256: downloads to DEST.part, verifies the sum, then renames. A mismatch deletes the file and stops.
fetch() {
  local url="$1" dest="$2" sum="$3"
  curl -fsSL -o "$dest.part" "$url" || { rm -f "$dest.part"; echo "Download failed: $url" >&2; exit 1; }
  if ! echo "$sum  $dest.part" | sha256sum -c - >/dev/null 2>&1; then
    rm -f "$dest.part"
    echo "SHA-256 mismatch for $url (expected $sum); file deleted." >&2
    exit 1
  fi
  mv "$dest.part" "$dest"
}

echo "== Piper =="
if [ ! -x "$ROOT/piper/piper/piper" ]; then
  fetch https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_linux_x86_64.tar.gz "$WORK/piper.tgz" a50cb45f355b7af1f6d758c1b360717877ba0a398cc8cbe6d2a7a3a26e225992
  tar xzf "$WORK/piper.tgz" -C "$ROOT/piper"
fi
# The voices are pinned to v1.0.0 of rhasspy/piper-voices (commit above): newer ones need Piper 1.5 (a different runtime).
voice_sha() { # voice ext
  case "$1.$2" in
    davefx.onnx) echo 6658b03b1a6c316ee4c265a9896abc1393353c2d9e1bca7d66c2c442e222a917 ;;
    davefx.onnx.json) echo 0e0dda87c732f6f38771ff274a6380d9252f327dca77aa2963d5fbdf9ec54842 ;;
    sharvard.onnx) echo 40febfb1679c69a4505ff311dc136e121e3419a13a290ef264fdf43ddedd0fb1 ;;
    sharvard.onnx.json) echo 7438c9b699c72b0c3388dae1b68d3f364dc66a2150fe554a1c11f03372957b2c ;;
  esac
}
for voice in davefx sharvard; do
  for ext in onnx onnx.json; do
    file="$ROOT/piper/es_ES-$voice-medium.$ext"
    [ -s "$file" ] || fetch "$HF/rhasspy/piper-voices/resolve/$PIPER_VOICES_REV/es/es_ES/$voice/medium/es_ES-$voice-medium.$ext" "$file" "$(voice_sha "$voice" "$ext")"
  done
done

echo "== whisper.cpp =="
if [ ! -x "$ROOT/whisper/whisper-cli" ]; then
  mkdir -p "$WORK/whisper-src"
  fetch https://github.com/ggml-org/whisper.cpp/archive/refs/tags/v1.8.2.tar.gz "$WORK/whisper.tgz" bcee25589bb8052d9e155369f6759a05729a2022d2a8085c1aa4345108523077
  tar xzf "$WORK/whisper.tgz" -C "$WORK/whisper-src" --strip-components=1
  cmake -S "$WORK/whisper-src" -B "$WORK/whisper-src/build" -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DWHISPER_BUILD_TESTS=OFF >/dev/null
  cmake --build "$WORK/whisper-src/build" -j"$(nproc)" --target whisper-cli
  cp "$WORK/whisper-src/build/bin/whisper-cli" "$ROOT/whisper/"
fi
whisper_sha() {
  case "$1" in
    small) echo 1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b ;;
    medium) echo 6c14d5adee5f86394037b4e4e8b59f1673b6cee10e3cf0b11bbdbee79c156208 ;;
    *) echo "Unsupported WHISPER_MODEL '$1': only small and medium have a pinned SHA-256." >&2; exit 1 ;;
  esac
}
for model in small ${WHISPER_MODEL:-}; do
  [ -s "$ROOT/whisper/ggml-$model.bin" ] || fetch "$HF/ggerganov/whisper.cpp/resolve/$WHISPER_MODELS_REV/ggml-$model.bin" "$ROOT/whisper/ggml-$model.bin" "$(whisper_sha "$model")"
done

echo "== RNNoise model =="
[ -s "$ROOT/models/rnnoise-bd.rnnn" ] || fetch "https://raw.githubusercontent.com/GregorR/rnnoise-models/$RNNOISE_MODELS_REV/beguiling-drafter-2018-08-30/bd.rnnn" "$ROOT/models/rnnoise-bd.rnnn" ae3f7411e1e6a884f839a4a145c394408398f09854dbc1216ee02faafc98a17b

rm -rf "$WORK"
echo "Done. Piper voices: $(ls "$ROOT"/piper/*.onnx | wc -l), whisper models: $(ls "$ROOT"/whisper/ggml-*.bin | wc -l)."
