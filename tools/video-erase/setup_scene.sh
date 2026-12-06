#!/usr/bin/env bash
# Part of the "Borrar objetos del vídeo" pack: the scene analysis (scene_prep.py). It finds every person of the clip with RT-DETR (Apache-2.0, boxes), cuts them out with the
# SAM 2 image predictor (Apache-2.0, the checkpoint setup.sh already installed) so that their pixels are never used to rebuild the background, and measures the camera motion
# (zoom, rotation, perspective) with a homography from SIFT + RANSAC (OpenCV, Apache-2.0). Everything here is permissively licensed; nothing is bundled with Muninn, this script
# downloads the weights on the user's machine into $MUNINN_TOOLS/video-erase/models/rtdetr. Run tools/video-erase/setup.sh first. About 170 MB. Idempotent, no root.
set -euo pipefail
. "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/paths.sh"

ROOT="$(muninn_tools_dir)/video-erase"
PY="$ROOT/env/bin/python"
[ -x "$PY" ] || { echo "Run tools/video-erase/setup.sh first."; exit 1; }
REVISION="df939e661d8c52e80608d1ec566561aabd25a4e7"          # huggingface.co/PekingU/rtdetr_r50vd (Apache-2.0)
HF="https://huggingface.co/PekingU/rtdetr_r50vd/resolve/$REVISION"
declare -A SHA=(
  [config.json]="2ed2a305c51eef46715eb755a02b2a266ecfb752936cc9574bb5714601c2742d"
  [preprocessor_config.json]="ffb4b9461a1dad746be8f0f9c8330ed7743a1ba5fba4f75c232cd281b3d4c64a"
  [model.safetensors]="5263d5521eff3e356f6cd8a371fd5dfb891725beda5f713674f79669115cdc64"
)

if command -v uv >/dev/null 2>&1; then
  uv pip install --python "$PY" "transformers==4.53.3" safetensors
else
  "$PY" -m pip install "transformers==4.53.3" safetensors
fi

mkdir -p "$ROOT/models/rtdetr"
for f in "${!SHA[@]}"; do
  target="$ROOT/models/rtdetr/$f"
  if [ ! -f "$target" ] || [ "$(sha256sum "$target" | cut -d' ' -f1)" != "${SHA[$f]}" ]; then
    curl -fsSL -o "$target" "$HF/$f"
  fi
  [ "$(sha256sum "$target" | cut -d' ' -f1)" = "${SHA[$f]}" ] || { echo "Checksum mismatch for $f"; rm -f "$target"; exit 1; }
done
cp "$(dirname "$0")/scene_prep.py" "$ROOT/scene_prep.py"
echo "Done. Muninn now leaves every person out of the background samples and follows zoom and rotation of the camera."
