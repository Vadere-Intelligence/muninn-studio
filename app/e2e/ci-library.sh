#!/usr/bin/env bash
# A stand-in for the sample library of the e2e battery (E2E_LIBRARY, normally ~/projects/photostory-media) made with ffmpeg alone, for the CI runner:
# 24 photos of different colours and patterns, two songs and a 30 s video with sound. Enough for the base film (00-create) and the journeys of the
# usability round; the specs that need real faces or real speech keep needing the real library.
set -euo pipefail
out="${1:?usage: ci-library.sh OUT_DIR}"
mkdir -p "$out/photos" "$out/music" "$out/videos"
ff() { ffmpeg -v error -y "$@"; }
sources=(testsrc2 smptehdbars rgbtestsrc mandelbrot)
for i in $(seq -w 1 24); do
  src="${sources[$((10#$i % 4))]}"
  # every photo different (a hue turn each), some of them vertical
  size=$([ $((10#$i % 5)) -eq 0 ] && echo 1080x1440 || echo 1600x1067)
  ff -f lavfi -i "$src=s=$size" -vf "hue=h=$((10#$i * 15))" -frames:v 1 -q:v 3 "$out/photos/photo-$i.jpg"
done
for n in a b; do
  freq=$([ "$n" = a ] && echo 330 || echo 440)
  ff -f lavfi -i "sine=frequency=$freq:duration=40" -f lavfi -i "anoisesrc=d=40:c=pink:a=0.05" -filter_complex "[0][1]amix=inputs=2,volume=2" -c:a libmp3lame -q:a 4 "$out/music/song-$n.mp3"
done
ff -f lavfi -i "testsrc2=s=1280x720:d=30:r=25" -f lavfi -i "sine=frequency=220:duration=30" -shortest -pix_fmt yuv420p -c:v libx264 -preset veryfast -c:a aac "$out/videos/sintel-trailer-speech-30s.mp4"
echo "sample library in $out"
