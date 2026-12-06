#!/usr/bin/env bash
# Optional pack "Borrar objetos del vídeo": installs ProPainter (S-Lab License 1.0, NON-COMMERCIAL USE ONLY) into $MUNINN_TOOLS/video-erase
# (default: the "tools" folder of Muninn's data folder). It is NEVER bundled with Muninn or its installers: the user installs it knowingly, for non-commercial use.
# Layout: env/ (python venv with pinned PyTorch), src/ (ProPainter at a pinned commit), src/weights/ (checked against SHA256).
# PyTorch: CUDA 12.4 wheels when an NVIDIA GPU is visible (any driver that supports CUDA 12.4 or newer), otherwise CPU wheels (works, but is
# very slow: expect 20 to 60 times longer than a GPU). Needs: curl, tar, python 3.10 to 3.12 (or `uv`, which fetches one). No root. Idempotent.
# Windows: run it from WSL2 or Git Bash, or do by hand what it does (venv, pip install the lines below, unpack the tarball, download the weights)
# and point MUNINN_VIDEOERASE_ROOT at the folder. macOS: same steps with the default PyTorch wheels (MPS is used when present).
set -euo pipefail
. "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/paths.sh"

ROOT="$(muninn_tools_dir)/video-erase"
COMMIT="326782529a63d997cab80ab21439b92ed422b3d3"
TORCH="2.5.1"
TORCHVISION="0.20.1"
HOST="https://github.com/sczhou/ProPainter"
declare -A SHA=(
  [ProPainter.pth]="12c070c4b48f374c91d8a2a17851140b85c159621080989f9e191bbc18bd6591"
  [raft-things.pth]="fcfa4125d6418f4de95d84aec20a3c5f4e205101715a79f193243c186ac9a7e1"
  [recurrent_flow_completion.pth]="22939a1a7900da878dbe1ccd011d646b1bfb30b8290039d8ff0e0c2fefbfd283"
)

echo "ProPainter is licensed for NON-COMMERCIAL use only (S-Lab License 1.0). Installing means you accept that. Ctrl+C to abort."
[ "${MUNINN_ACCEPT_PROPAINTER_LICENSE:-}" = "1" ] || sleep 5

mkdir -p "$ROOT/src/weights"
echo "== ProPainter source ($COMMIT) =="
if [ ! -f "$ROOT/src/inference_propainter.py" ]; then
  curl -fsSL "$HOST/archive/$COMMIT.tar.gz" | tar xz -C "$ROOT/src" --strip-components=1
fi
echo "$COMMIT" > "$ROOT/src/COMMIT"

echo "== Python environment =="
if [ ! -x "$ROOT/env/bin/python" ]; then
  if command -v uv >/dev/null 2>&1; then
    uv venv --python 3.11 "$ROOT/env"
  else
    python3 -m venv "$ROOT/env"
  fi
fi
if command -v uv >/dev/null 2>&1; then
  PIP=(uv pip install --python "$ROOT/env/bin/python")
else
  PIP=("$ROOT/env/bin/python" -m pip install)
fi
INDEX="https://download.pytorch.org/whl/cpu"
if command -v nvidia-smi >/dev/null 2>&1 && nvidia-smi -L >/dev/null 2>&1; then
  INDEX="https://download.pytorch.org/whl/cu124"
else
  echo "No NVIDIA GPU found: installing the CPU build of PyTorch. Video removal will work but be very slow."
fi
if [ "$(uname)" = "Darwin" ]; then
  "${PIP[@]}" "torch==$TORCH" "torchvision==$TORCHVISION"
else
  "${PIP[@]}" "torch==$TORCH" "torchvision==$TORCHVISION" --index-url "$INDEX"
fi
"${PIP[@]}" "numpy<2" scipy "opencv-python-headless<4.11" einops addict future pyyaml requests tqdm scikit-image imageio-ffmpeg av timm yapf matplotlib

echo "== SAM 2 video tracker (Apache-2.0, official facebookresearch/sam2 at a pinned commit) =="
SAM2_COMMIT="2b90b9f5ceec907a1c18123530e92e794ad901a4"
SAM2_CKPT="sam2.1_hiera_tiny.pt"
SAM2_SHA="7402e0d864fa82708a20fbd15bc84245c2f26dff0eb43a4b5b93452deb34be69"
"${PIP[@]}" setuptools wheel hydra-core iopath
# Not the PyPI package called "sam2" (a third-party fork): the official source, without its optional CUDA extension.
SAM2_BUILD_ALLOW_ERRORS=1 SAM2_BUILD_CUDA=0 "${PIP[@]}" --no-deps --no-build-isolation "https://github.com/facebookresearch/sam2/archive/$SAM2_COMMIT.tar.gz"
mkdir -p "$ROOT/models"
if [ ! -f "$ROOT/models/$SAM2_CKPT" ] || [ "$(sha256sum "$ROOT/models/$SAM2_CKPT" | cut -d' ' -f1)" != "$SAM2_SHA" ]; then
  curl -fsSL -o "$ROOT/models/$SAM2_CKPT" "https://dl.fbaipublicfiles.com/segment_anything_2/092824/$SAM2_CKPT"
fi
[ "$(sha256sum "$ROOT/models/$SAM2_CKPT" | cut -d' ' -f1)" = "$SAM2_SHA" ] || { echo "Checksum mismatch for $SAM2_CKPT"; rm -f "$ROOT/models/$SAM2_CKPT"; exit 1; }
cp "$(dirname "$0")/sam2_track.py" "$ROOT/sam2_track.py"

echo "== Weights =="
for f in "${!SHA[@]}"; do
  target="$ROOT/src/weights/$f"
  if [ ! -f "$target" ] || [ "$(sha256sum "$target" | cut -d' ' -f1)" != "${SHA[$f]}" ]; then
    curl -fsSL -o "$target" "$HOST/releases/download/v0.1.0/$f"
  fi
  [ "$(sha256sum "$target" | cut -d' ' -f1)" = "${SHA[$f]}" ] || { echo "Checksum mismatch for $f"; rm -f "$target"; exit 1; }
done

"$ROOT/env/bin/python" -c "import torch; print('torch', torch.__version__, 'cuda', torch.cuda.is_available())"
echo "Done. Muninn finds the pack in $ROOT (override with MUNINN_VIDEOERASE_ROOT)."
