#!/usr/bin/env bash
# Supported systems: Linux, macOS and Windows (Git Bash); the CUDA step runs on Linux only. Needs: uv, curl, unzip, sha256sum.
# Reproduce every model Muninn.Analysis needs. Idempotent. No sudo.
#   tools/export-models/setup_models.sh [TOOLS_DIR]    (default TOOLS_DIR: MUNINN_TOOLS, else the "tools" folder of Muninn's data folder)
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
. "$HERE/../paths.sh"
TOOLS="${1:-$(muninn_tools_dir)}"
# Models: MUNINN_MODELS, else <tools>/models when the tools folder was chosen (argument or MUNINN_TOOLS), else <data>/models like the app.
if [[ -n "${MUNINN_MODELS:-}" ]]; then
  MODELS="$MUNINN_MODELS"
elif [[ -n "${1:-}" || -n "${MUNINN_TOOLS:-}" ]]; then
  MODELS="$TOOLS/models"
else
  MODELS="$(dirname "$TOOLS")/models"
fi
ENVDIR="$TOOLS/export-env"
CUDA_LIBS="$TOOLS/cuda13-libs"
mkdir -p "$MODELS"

fetch() { # url file sha256
  mkdir -p "$(dirname "$MODELS/$2")"
  if [[ ! -f "$MODELS/$2" ]]; then
    curl -fsSL -o "$MODELS/$2.part" "$1" || { rm -f "$MODELS/$2.part"; echo "Download failed: $1" >&2; exit 1; }
    echo "$3  $MODELS/$2.part" | sha256sum -c - >/dev/null || { rm -f "$MODELS/$2.part"; echo "SHA256 mismatch for $2" >&2; exit 1; }
    mv "$MODELS/$2.part" "$MODELS/$2"
  else
    echo "$3  $MODELS/$2" | sha256sum -c - >/dev/null || { echo "SHA256 mismatch for existing $2 (delete it to download again)" >&2; exit 1; }
  fi
  echo "ok $2"
}

# 1. models that ship as ONNX (opencv_zoo, silero) + the LAION MLP weights
fetch "https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx" yunet.onnx 8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4
fetch "https://github.com/opencv/opencv_zoo/raw/main/models/face_recognition_sface/face_recognition_sface_2021dec.onnx" sface.onnx 0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79
fetch "https://github.com/snakers4/silero-vad/raw/master/src/silero_vad/data/silero_vad.onnx" silero_vad.onnx f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31
fetch "https://github.com/christophschuhmann/improved-aesthetic-predictor/raw/main/sac%2Blogos%2Bava1-l14-linearMSE.pth" aesthetic_l14.pth 21dd590f3ccdc646f0d53120778b296013b096a035a2718c9cb0d511bff0f1e0

# 2. isolated export environment (CPU torch; only used to export, never at runtime)
# uv puts the interpreter in .venv/Scripts/python.exe on Windows (Git Bash) and .venv/bin/python elsewhere.
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) VENV_PY="$ENVDIR/.venv/Scripts/python.exe" ;; *) VENV_PY="$VENV_PY" ;; esac
if [[ ! -x "$VENV_PY" ]]; then
  mkdir -p "$ENVDIR"
  uv venv --python 3.12 "$ENVDIR/.venv"
  uv pip install --python "$VENV_PY" torch torchaudio torchvision --index-url https://download.pytorch.org/whl/cpu
  uv pip install --python "$VENV_PY" onnx onnxruntime onnxscript open_clip_torch beat_this numpy soundfile soxr huggingface_hub pillow opencv-python-headless
fi
PY="$VENV_PY"

# 3. CLIP ViT-L/14 image encoder + aesthetic MLP + tag text embeddings
if [[ ! -f "$MODELS/clip_vit_l14_image.onnx" ]]; then "$PY" "$HERE/export_clip.py" "$MODELS"; else "$PY" "$HERE/export_clip.py" "$MODELS" --tags-only; fi

# 4. beat_this (final0) -> ONNX + mel filterbank. Pass audio files after TOOLS to also write Python reference beats for parity checks.
if [[ ! -f "$MODELS/beat_this.onnx" ]]; then "$PY" "$HERE/export_beat_this.py" "$MODELS" "${@:2}"; fi

# 4 ter. CLIP text encoder (same OpenAI ViT-L/14 weights as the image encoder, Xenova's ONNX export of the HF model) + BPE vocabulary: smart search by content
fetch "https://huggingface.co/Xenova/clip-vit-large-patch14/resolve/main/onnx/text_model.onnx" clip_vit_l14_text.onnx a86051a90491b97e2ea1d0351ef664926735bca7536034384f901915ee91fd69
fetch "https://huggingface.co/Xenova/clip-vit-large-patch14/resolve/main/vocab.json" clip_vocab.json 5047b556ce86ccaf6aa22b3ffccfc52d391ea4accdab9c2f2407da5b742d4363
fetch "https://huggingface.co/Xenova/clip-vit-large-patch14/resolve/main/merges.txt" clip_merges.txt 9fd691f7c8039210e0fced15865466c65820d09b63988b0174bfe25de299051a

# 4 bis. Real-ESRGAN realesr-general-x4v3 (BSD-3-Clause) -> ONNX: upscaling of small photos ("Ampliar con IA")
if [[ ! -f "$MODELS/realesrgan_x4v3.onnx" ]]; then
  mkdir -p "$TOOLS/dl"
  if [[ ! -f "$TOOLS/dl/realesr-general-x4v3.pth" ]]; then curl -sSL --fail -o "$TOOLS/dl/realesr-general-x4v3.pth" "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesr-general-x4v3.pth"; fi
  echo "8dc7edb9ac80ccdc30c3a5dca6616509367f05fbc184ad95b731f05bece96292  $TOOLS/dl/realesr-general-x4v3.pth" | sha256sum -c - >/dev/null || { echo "SHA256 mismatch for realesr-general-x4v3.pth" >&2; exit 1; }
  "$PY" "$HERE/export_realesrgan.py" "$MODELS" "$TOOLS/dl/realesr-general-x4v3.pth"
fi

# 4 bis 2. RIFE 4.25 lite (Practical-RIFE by hzwer, MIT) ONNX: AI frame interpolation ("IA (RIFE)" slow motion, "Suavizar movimiento" on export). Optional.
# Not exported here: t9749/rife-4.25-lite-onnx on Hugging Face publishes the export (with its export script) of hzwer's own 4.25 lite weights; we pin its SHA256.
if [[ ! -f "$MODELS/rife_v425lite.onnx" ]]; then
  fetch "https://huggingface.co/t9749/rife-4.25-lite-onnx/resolve/main/rife_v425lite.onnx" rife_v425lite.onnx 702802d0862ab78f2d72133c6bc3768e7e89b81756f7cd51d1055a2fe3d06577
fi

# 4 ter. GFPGAN v1.4 (Apache-2.0) -> ONNX: face restoration ("Restaurar foto"). The network definition comes from the `gfpgan` pip package (no deps, only its archs/ files are read).
if [[ ! -f "$MODELS/gfpgan_v14.onnx" ]]; then
  mkdir -p "$TOOLS/dl"
  if [[ ! -f "$TOOLS/dl/GFPGANv1.4.pth" ]]; then curl -sSL --fail -o "$TOOLS/dl/GFPGANv1.4.pth" "https://github.com/TencentARC/GFPGAN/releases/download/v1.3.4/GFPGANv1.4.pth"; fi
  echo "e2cd4703ab14f4d01fd1383a8a8b266f9a5833dacee8e6a79d3bf21a1b6be5ad  $TOOLS/dl/GFPGANv1.4.pth" | sha256sum -c - >/dev/null || { echo "SHA256 mismatch for GFPGANv1.4.pth" >&2; exit 1; }
  if [[ ! -d "$TOOLS/dl/gfpgan-src/gfpgan" ]]; then uv pip install --python "$PY" --target "$TOOLS/dl/gfpgan-src" --no-deps gfpgan; fi
  "$PY" "$HERE/export_gfpgan.py" "$MODELS" "$TOOLS/dl/GFPGANv1.4.pth" "$TOOLS/dl/gfpgan-src"
fi

# 4 quater. DDColor-T `ddcolor_paper_tiny` (Apache-2.0, code and weights) -> ONNX: colourising of black and white and sepia photos ("Colorear foto"). The network code is the repo's ddcolor/ and basicsr/archs/ folders (pinned commit).
if [[ ! -f "$MODELS/ddcolor_tiny.onnx" ]]; then
  mkdir -p "$TOOLS/dl/ddcolor"
  DDC=2adb63f2656ac41cbdf7b894cddd94121a3faf13
  if [[ ! -f "$TOOLS/dl/ddcolor/ddcolor_paper_tiny.bin" ]]; then curl -sSL --fail -o "$TOOLS/dl/ddcolor/ddcolor_paper_tiny.bin" "https://huggingface.co/piddnad/ddcolor_paper_tiny/resolve/main/pytorch_model.bin"; fi
  echo "8a1277bc90a1bfbb6d2d83933a9a6bc821931879ca93e26e4fcec12165d41fce  $TOOLS/dl/ddcolor/ddcolor_paper_tiny.bin" | sha256sum -c - >/dev/null || { echo "SHA256 mismatch for ddcolor_paper_tiny.bin" >&2; exit 1; }
  if [[ ! -d "$TOOLS/dl/ddcolor/DDColor-$DDC" ]]; then
    curl -sSL --fail -o "$TOOLS/dl/ddcolor/src.zip" "https://github.com/piddnad/DDColor/archive/$DDC.zip"
    echo "1000093452597d7a285955e7bb6c5f34d2515afd4c676ae8b0c84970e8b24326  $TOOLS/dl/ddcolor/src.zip" | sha256sum -c - >/dev/null || { rm -f "$TOOLS/dl/ddcolor/src.zip"; echo "SHA256 mismatch for DDColor source" >&2; exit 1; }
    unzip -oq "$TOOLS/dl/ddcolor/src.zip" -d "$TOOLS/dl/ddcolor"
  fi
  "$PY" "$HERE/export_ddcolor.py" "$MODELS" "$TOOLS/dl/ddcolor/ddcolor_paper_tiny.bin" "$TOOLS/dl/ddcolor/DDColor-$DDC"
fi

# 4 quinquies. Fast neural style transfer (ONNX model zoo vision/style_transfer/fast_neural_style, BSD-3-Clause, from pytorch/examples; ~6.7 MB each): "Estilo artístico". The zoo files declare a fixed 224x224 input, so prepare_style.py frees height and width. Original files are checked by SHA256.
STYLE_URL="https://media.githubusercontent.com/media/onnx/models/main/validated/vision/style_transfer/fast_neural_style/model"
style_model() { # zoo-name output-file sha256
  if [[ ! -f "$MODELS/$2" ]]; then
    mkdir -p "$TOOLS/dl/style"
    if [[ ! -f "$TOOLS/dl/style/$1-9.onnx" ]]; then curl -sSL --fail -o "$TOOLS/dl/style/$1-9.onnx" "$STYLE_URL/$1-9.onnx"; fi
    echo "$3  $TOOLS/dl/style/$1-9.onnx" | sha256sum -c - >/dev/null || { echo "SHA256 mismatch for $1-9.onnx" >&2; exit 1; }
    "$PY" "$HERE/prepare_style.py" "$TOOLS/dl/style/$1-9.onnx" "$MODELS/$2"
  fi
  echo "ok $2"
}
style_model mosaic style_mosaic.onnx fa646dedade881243f8d5a2ceb7de2b93675b21fc24f7482894ac4851a9a0a47
style_model candy style_candy.onnx 9d11a3529d1e547da6ae07201d93484dbab2ec0a3614535752c8f40f0fe2968a
style_model udnie style_udnie.onnx 8656b6ce7dec8f22ee13c2d557d6b67bd6f550dde88d0f2e7c9972aeb765cc0d
style_model rain-princess style_rain_princess.onnx 4162912e6f75fedef6f810ae989b9e10d3d5d43308dab34b027c850cf255e152
style_model pointilism style_pointilism.onnx 5ee2b8d4d6bc60a777f54e0fe96a1b717360a004b79d56c67390d4a975b14d98

# 5b. "Borrar objetos" in high quality (optional, 2.1 GB, only with MUNINN_ERASE_HQ=1): Stable Diffusion 1.5 inpainting as fp16 ONNX (RanaLLC's conversion of the
# stable-diffusion-v1-5 inpainting weights; CreativeML OpenRAIL-M, personal and commercial use allowed with the use restrictions of the licence). Needs the CLIP tokeniser files of the search feature.
if [[ "${MUNINN_ERASE_HQ:-0}" == "1" ]]; then
  SD="https://huggingface.co/RanaLLC/stable-diffusion-v1-5-inpainting-onnx-fp16/resolve/main"
  fetch "$SD/unet/model.onnx" sd15-inpaint/unet/model.onnx a3726e1944ec2fbc9596096cd001520aea789367f329360ee34eb520c751de16
  fetch "$SD/text_encoder/model.onnx" sd15-inpaint/text_encoder/model.onnx 8af516fb184866f8caed192ca3bf0636ef9d40d4f7799c05600cae431d18d8d1
  fetch "$SD/vae_encoder/model.onnx" sd15-inpaint/vae_encoder/model.onnx f0da9070d007def0d6a4e7c10a21462bb6172e460ef2587c3fe91191397b4cea
  fetch "$SD/vae_decoder/model.onnx" sd15-inpaint/vae_decoder/model.onnx ce0ffca3fcfd0a2729a88d8d90dabf35c66d237404997e0461d52e46ac7a91bc
fi

# 6. GeoNames (CC-BY 4.0, https://www.geonames.org): offline reverse geocoding for the intro slide. Photo coordinates never leave the machine.
GEO="$TOOLS/geonames"
mkdir -p "$GEO"
for f in cities1000.zip admin1CodesASCII.txt countryInfo.txt; do
  if [[ ! -f "$GEO/$f" ]]; then curl -sSL --fail -o "$GEO/$f.part" "https://download.geonames.org/export/dump/$f" && mv "$GEO/$f.part" "$GEO/$f"; fi
done
if [[ ! -f "$GEO/cities1000.txt" ]]; then unzip -oq "$GEO/cities1000.zip" cities1000.txt -d "$GEO"; fi
echo "ok geonames ($(wc -l < "$GEO/cities1000.txt") places)"

# 5. "Borrar objetos": LaMa big-lama (Apache-2.0, Carve's ONNX export, fixed 512x512) fills the hole; SAM 2 Hiera-small (Apache-2.0, vietanhdev's ONNX export) finds the object from a click. Optional: without them the feature explains what is missing.
fetch "https://huggingface.co/Carve/LaMa-ONNX/resolve/main/lama_fp32.onnx" lama_fp32.onnx 1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6
fetch "https://huggingface.co/vietanhdev/segment-anything-2-onnx-models/resolve/main/sam2_hiera_small.encoder.onnx" sam2_small_encoder.onnx f6a7c74dee5b2e71cce3f0475b778f0f28fa3e6c3646c79027302123d2197f40
fetch "https://huggingface.co/vietanhdev/segment-anything-2-onnx-models/resolve/main/sam2_hiera_small.decoder.onnx" sam2_small_decoder.onnx e07f799d2afe8640ef21f47096ad154d9289bb53041191499ebbea8933ef047b
fetch "https://github.com/danielgatis/rembg/releases/download/v0.0.0/isnet-general-use.onnx" isnet-general-use.onnx 60920e99c45464f2ba57bee2ad08c919a52bbf852739e96947fbb4358c0d964a

# 5b. "Foto en 3D": Depth Anything V2 Small (Apache-2.0, onnx-community ONNX export, fp32, pinned to a commit) gives the depth of a photo; LaMa (step 5) fills what the camera uncovers. Optional: without it the 3D effect is not offered.
fetch "https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/4472b7362082ad9968fee890ca0f1e5aca36b93d/onnx/model.onnx" depth_anything_v2_small.onnx afb6a5c28f3b6bf1618c6e43f02073ef9dfdc70e937502d51603e57b0a1df10c

# 6. Photo descriptions for title suggestions: Florence-2 base (Microsoft, MIT), ONNX export by onnx-community (fp32). Optional: without it the suggestions use only place, date and tags.
mkdir -p "$MODELS/florence2"
FLO="https://huggingface.co/onnx-community/Florence-2-base/resolve/main"
fetch "$FLO/onnx/vision_encoder.onnx" florence2/vision_encoder.onnx 2c7464fce495ea43b415b48afe7dbe84a9ebbe0cfe3c31fdd81c6dd66b39ff75
fetch "$FLO/onnx/embed_tokens.onnx" florence2/embed_tokens.onnx fec0fd20276af861afb6a23a11544bf1378c05e2a41001b610cc281e244c4b20
fetch "$FLO/onnx/encoder_model.onnx" florence2/encoder_model.onnx b155b5a0e56a4244c62060751bb1b70dfe481015d0dbfa6d19b1912d9e58da0d
fetch "$FLO/onnx/decoder_model.onnx" florence2/decoder_model.onnx 783ca1b3f3a47fe5771d1150a3a569cae00433fd78a927d662f50809d0010b72
fetch "$FLO/vocab.json" florence2/vocab.json ed19656ea1707df69134c4af35c8ceda2cc9860bf2c3495026153a133670ab5e
fetch "$FLO/merges.txt" florence2/merges.txt 1ce1664773c50f3e0cc8842619a93edc4624525b728b188a9e0be33b7726adc5

# 7. (Linux only, last so a failure here cannot stop the models above) CUDA 13 + cuDNN 9 runtime libraries for ONNX Runtime GPU 1.30 (from PyPI nvidia-* wheels; no system install needed)
if [[ "$(uname -s)" == "Linux" && ! -d "$CUDA_LIBS/nvidia" ]]; then
  uv pip install --python "$PY" --target "$CUDA_LIBS" nvidia-cudnn-cu13 nvidia-curand nvidia-cublas nvidia-cuda-runtime nvidia-cufft
fi
echo "done. Tell Muninn where the models are: set MUNINN_MODELS=$MODELS (or MUNINN_TOOLS=$TOOLS, the app also reads <tools>/models). For an app started from the Dock, Finder or Start menu, set it system-wide or pick the folder on the first-run screen.$([[ "$(uname -s)" == "Linux" ]] && echo " MUNINN_CUDA_LIBS=$CUDA_LIBS/nvidia/cu13/lib:$CUDA_LIBS/nvidia/cudnn/lib is only needed if the libraries are not in the default place.")"
