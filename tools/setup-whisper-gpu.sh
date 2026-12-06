#!/usr/bin/env bash
# Supported systems: Linux x86_64 with an NVIDIA GPU only (x86_64 wheels, /usr/lib/libcuda.so, nproc). Wheels and source are pinned and checked by SHA-256.
# Builds whisper.cpp with CUDA, without root and without a CUDA toolkit install, into $MUNINN_TOOLS/whisper-cuda (default: the "tools" folder of Muninn's data folder).
# The toolkit pieces come from NVIDIA's PyPI wheels (nvcc, nvvm, crt, cccl); the runtime libraries (cudart, cublas) are the ones of cuda13-libs,
# which tools/export-models/setup_models.sh already installs for the ONNX models. Muninn uses this build on its own and falls back to the CPU
# build (tools/setup-audio.sh) when it is missing or fails. Measured on an RTX 4060 Laptop: 2 min of speech, "small" 47 s CPU -> 4 s GPU,
# "medium" 163 s CPU -> 7 s GPU. Needs: curl, unzip, cmake, a C++ compiler. Idempotent.
set -euo pipefail
. "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/paths.sh"

ROOT="$(muninn_tools_dir)"
WORK="$ROOT/dl/whispercuda"
CUDA="$ROOT/cuda13-root"
ARCH="${CUDA_ARCH:-89}" # 89 = RTX 40xx; 86 = RTX 30xx; 75 = RTX 20xx
LIBS="$ROOT/cuda13-libs/nvidia/cu13"
[ -d "$LIBS/lib" ] || { echo "Missing $LIBS: run tools/export-models/setup_models.sh first (it installs the CUDA 13 runtime libraries)."; exit 1; }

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

# Exact linux x86_64 wheels (name|URL|SHA-256, from https://pypi.org/pypi/<package>/<version>/json).
WHEELS=(
  "nvidia-cuda-nvcc|https://files.pythonhosted.org/packages/0b/7d/21c734e63423dc53fb1b1ebbb6dee84e9ccafbeeaa30e9ae07e6fdcdd15b/nvidia_cuda_nvcc-13.5.37-py3-none-manylinux2014_x86_64.manylinux_2_17_x86_64.whl|f5c4f7ead5d964fb4af42bbf1e6d3ec3c1e6e9d83b53749f691d387e7fcaa3a7"
  "nvidia-nvvm|https://files.pythonhosted.org/packages/23/dc/c7089283bad8e8089825b0cae0898f8a89b5d27bdb2edea5266d259101e1/nvidia_nvvm-13.5.37-py3-none-manylinux2010_x86_64.manylinux_2_12_x86_64.whl|c41bfa362e407405163f103c2229f0765f8cc2ed7d148b754dc77f228bf7e070"
  "nvidia-cuda-crt|https://files.pythonhosted.org/packages/d5/ac/fb3ca43f437405ce33fd8ba64503148fdc9198265f26f8ecd1bd6e76338/nvidia_cuda_crt-13.5.37-py3-none-manylinux2014_x86_64.manylinux_2_17_x86_64.whl|e898b7f73d3035fa89915a3f7bf3b54a73e90249746111aed295822c4729bb29"
  "nvidia-cuda-cccl|https://files.pythonhosted.org/packages/a7/7e/4aa67cca14e0558b5a151a692f5ffe609930cdfc20d16c7a584de68424d4/nvidia_cuda_cccl-13.3.5.0.6-py3-none-manylinux2014_x86_64.manylinux_2_17_x86_64.whl|d5230098fa2df5021e1a00c0c4eee41797671a91119d31e892463e5ccf3ee326"
)

echo "== CUDA toolkit pieces =="
if [ ! -x "$CUDA/bin/nvcc" ]; then
  mkdir -p "$CUDA" "$WORK/wheels"
  for entry in "${WHEELS[@]}"; do
    IFS='|' read -r pkg url sum <<<"$entry"
    fetch "$url" "$WORK/wheels/$pkg.whl" "$sum"
    unzip -qo "$WORK/wheels/$pkg.whl" -d "$WORK/wheels/$pkg"
    cp -a "$WORK/wheels/$pkg/nvidia/cu13/." "$CUDA/"
  done
  cp -an "$LIBS/include/." "$CUDA/include/"
  cp -an "$LIBS/lib/." "$CUDA/lib/"
  for lib in libcudart libcublas libcublasLt; do ln -sf "$lib.so.13" "$CUDA/lib/$lib.so"; done
  rm -rf "$WORK/wheels"
fi

echo "== whisper.cpp (CUDA) =="
mkdir -p "$WORK/src"
if [ ! -f "$WORK/src/CMakeLists.txt" ]; then
  fetch https://codeload.github.com/ggml-org/whisper.cpp/tar.gz/refs/tags/v1.8.2 "$WORK/whisper.tgz" bcee25589bb8052d9e155369f6759a05729a2022d2a8085c1aa4345108523077
  tar xzf "$WORK/whisper.tgz" -C "$WORK/src" --strip-components=1
fi
export PATH="$CUDA/bin:$PATH"
# -allow-unsupported-compiler: Arch ships a GCC newer than the ones this CUDA release lists; the build works with it.
cmake -S "$WORK/src" -B "$WORK/src/build" -DCMAKE_BUILD_TYPE=Release -DGGML_CUDA=ON -DBUILD_SHARED_LIBS=ON -DWHISPER_BUILD_TESTS=OFF \
  -DCMAKE_CUDA_COMPILER="$CUDA/bin/nvcc" -DCUDAToolkit_ROOT="$CUDA" -DCMAKE_CUDA_ARCHITECTURES="$ARCH" \
  -DCMAKE_CUDA_FLAGS="-allow-unsupported-compiler" -DCUDA_cuda_driver_LIBRARY=/usr/lib/libcuda.so >/dev/null
cmake --build "$WORK/src/build" -j"$(nproc)" --target whisper-cli

OUT="$ROOT/whisper-cuda"
mkdir -p "$OUT"
cp -a "$WORK/src/build/bin/whisper-cli" "$OUT/"
cp -a "$WORK/src/build/src/libwhisper.so"* "$WORK/src/build/ggml/src/libggml"*.so* "$WORK/src/build/ggml/src/ggml-cuda/libggml-cuda.so"* "$OUT/"
rm -rf "$WORK"
echo "Done: $OUT/whisper-cli (Muninn sets LD_LIBRARY_PATH to $OUT and $CUDA/lib by itself)."
