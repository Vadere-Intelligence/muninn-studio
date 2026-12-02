#!/usr/bin/env bash
# Builds whisper.cpp with CUDA, without root and without a CUDA toolkit install, into $MUNINN_TOOLS/whisper-cuda (default ~/projects/photostory-tools).
# The toolkit pieces come from NVIDIA's PyPI wheels (nvcc, nvvm, crt, cccl); the runtime libraries (cudart, cublas) are the ones of cuda13-libs,
# which tools/export-models/setup_models.sh already installs for the ONNX models. Muninn uses this build on its own and falls back to the CPU
# build (tools/setup-audio.sh) when it is missing or fails. Measured on an RTX 4060 Laptop: 2 min of speech, "small" 47 s CPU -> 4 s GPU,
# "medium" 163 s CPU -> 7 s GPU. Needs: curl, unzip, cmake, a C++ compiler. Idempotent.
set -euo pipefail

ROOT="${MUNINN_TOOLS:-$HOME/projects/photostory-tools}"
WORK="$ROOT/dl/whispercuda"
CUDA="$ROOT/cuda13-root"
ARCH="${CUDA_ARCH:-89}" # 89 = RTX 40xx; 86 = RTX 30xx; 75 = RTX 20xx
LIBS="$ROOT/cuda13-libs/nvidia/cu13"
[ -d "$LIBS/lib" ] || { echo "Missing $LIBS: run tools/export-models/setup_models.sh first (it installs the CUDA 13 runtime libraries)."; exit 1; }

wheel_url() { # PyPI name -> URL of the linux x86_64 wheel
  curl -fsS "https://pypi.org/pypi/$1/json" | python3 -c "
import json, sys
for u in json.load(sys.stdin)['urls']:
    if 'x86_64' in u['filename'] and 'linux' in u['filename']:
        print(u['url']); break"
}

echo "== CUDA toolkit pieces =="
if [ ! -x "$CUDA/bin/nvcc" ]; then
  mkdir -p "$CUDA" "$WORK/wheels"
  for pkg in nvidia-cuda-nvcc nvidia-nvvm nvidia-cuda-crt nvidia-cuda-cccl; do
    curl -fsSL -o "$WORK/wheels/$pkg.whl" "$(wheel_url "$pkg")"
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
  curl -fsSL https://codeload.github.com/ggml-org/whisper.cpp/tar.gz/refs/tags/v1.8.2 | tar xz -C "$WORK/src" --strip-components=1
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
