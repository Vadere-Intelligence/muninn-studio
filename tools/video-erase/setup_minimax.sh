#!/usr/bin/env bash
# Optional addition to the "Borrar objetos del vídeo" pack: MiniMax-Remover, a video diffusion model that fills what no frame ever shows
# (and the parts hidden behind other people). Its WEIGHTS are CC BY-NC 4.0 (NON-COMMERCIAL USE ONLY) and its source repository states no licence at all;
# Muninn therefore never bundles or redistributes them: this script downloads the pinned source and weights on the user's machine, into
# $MUNINN_TOOLS/video-erase/minimax. Run tools/video-erase/setup.sh first (it creates the Python environment). ProPainter stays as the fallback.
# Needs about 3 GB of disk and, to be useful, a NVIDIA card with 8 GB (it uses about 6 GB at 768 px). Idempotent, no root.
set -euo pipefail

ROOT="${MUNINN_TOOLS:-$HOME/projects/photostory-tools}/video-erase"
PY="$ROOT/env/bin/python"
[ -x "$PY" ] || { echo "Run tools/video-erase/setup.sh first."; exit 1; }
COMMIT="28e12b450d8a72a7547b86940a4985e6ad90d75b"            # github.com/zibojia/MiniMax-Remover
REVISION="889e41651d903bcef2d2aea307155812b6d326fd"          # huggingface.co/zibojia/minimax-remover
SRC="https://github.com/zibojia/MiniMax-Remover"
HF="https://huggingface.co/zibojia/minimax-remover/resolve/$REVISION"
declare -A SHA=(
  [vae/config.json]="f0c1cc1d7decb5badc384f54691746a27a9aeff49f7ebca974e583389342d527"
  [vae/diffusion_pytorch_model.safetensors]="d6e524b3fffede1787a74e81b30976dce5400c4439ba64222168e607ed19e793"
  [transformer/config.json]="7d218c1d52a04e9e4f0e89ca72c9743daa408177e3bdccde90de1334801f8f77"
  [transformer/diffusion_pytorch_model.safetensors]="a379d98432970f614befb260357153edcd01a99748cf7f6dabe1a230c159b213"
  [scheduler/scheduler_config.json]="3fed2abbd9bbc301a74db01947198057ec5049808910dccab320925bf27bea6e"
)

echo "MiniMax-Remover weights are licensed CC BY-NC 4.0: non-commercial use only. Installing means you accept that. Ctrl+C to abort."
[ "${MUNINN_ACCEPT_MINIMAX_LICENSE:-}" = "1" ] || sleep 5

if command -v uv >/dev/null 2>&1; then
  uv pip install --python "$PY" diffusers==0.33.1 accelerate==0.30.1 "huggingface_hub==0.32.4" transformers
else
  "$PY" -m pip install diffusers==0.33.1 accelerate==0.30.1 "huggingface_hub==0.32.4" transformers
fi

mkdir -p "$ROOT/minimax/src"
if [ ! -f "$ROOT/minimax/src/pipeline_minimax_remover.py" ]; then
  curl -fsSL "$SRC/archive/$COMMIT.tar.gz" | tar xz -C "$ROOT/minimax/src" --strip-components=1
fi
echo "$COMMIT" > "$ROOT/minimax/src/COMMIT"
for f in "${!SHA[@]}"; do
  target="$ROOT/minimax/$f"
  mkdir -p "$(dirname "$target")"
  if [ ! -f "$target" ] || [ "$(sha256sum "$target" | cut -d' ' -f1)" != "${SHA[$f]}" ]; then
    curl -fsSL -o "$target" "$HF/$f"
  fi
  [ "$(sha256sum "$target" | cut -d' ' -f1)" = "${SHA[$f]}" ] || { echo "Checksum mismatch for $f"; rm -f "$target"; exit 1; }
done
cp "$(dirname "$0")/minimax_fill.py" "$ROOT/minimax_fill.py"
echo "Done. Muninn uses MiniMax-Remover for what the clean plate cannot rebuild and falls back to ProPainter when it runs out of graphics memory."
