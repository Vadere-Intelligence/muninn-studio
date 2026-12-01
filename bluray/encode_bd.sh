#!/usr/bin/env bash
# Encodes a source file into Blu-ray compliant elementary streams:
#   <outdir>/<name>.264        H.264 High@4.1, 1080p23.976, VBV 30 Mbit buffer / 25 Mbps max, closed GOP of 24
#   <outdir>/<name>_a<N>.ac3   one AC-3 48 kHz file per audio track (stereo, 384 kbps)
#
# Usage: encode_bd.sh <input> <outdir> <name>
set -euo pipefail

IN="$1"
OUTDIR="$2"
NAME="$3"
mkdir -p "${OUTDIR}"

# bluray-compat=1 forces: closed GOP, b-pyramid strict, weightp 0, no open-gop, slices, aud, nal-hrd vbr...
# Max rate is kept well below the 40 Mbps limit (mux rate of the disc is 48 Mbps total).
X264_PARAMS="bluray-compat=1:level=4.1:vbv-maxrate=25000:vbv-bufsize=30000:keyint=24:min-keyint=1:open-gop=0:bframes=3:ref=4:slices=4:nal-hrd=vbr:aud=1:colorprim=bt709:transfer=bt709:colormatrix=bt709:fullrange=off"

ffmpeg -hide_banner -loglevel error -y -i "${IN}" -map 0:v:0 -an \
  -vf "scale=1920:1080:flags=lanczos,fps=24000/1001,format=yuv420p,setsar=1" \
  -c:v libx264 -preset medium -profile:v high -level:v 4.1 -b:v 15M \
  -x264-params "${X264_PARAMS}" \
  -f h264 "${OUTDIR}/${NAME}.264"

# Audio: every audio track to its own AC-3 file.
NAUDIO="$(ffprobe -v error -select_streams a -show_entries stream=index -of csv=p=0 "${IN}" | wc -l)"
for ((i = 0; i < NAUDIO; i++)); do
  ffmpeg -hide_banner -loglevel error -y -i "${IN}" -map "0:a:${i}" -vn \
    -c:a ac3 -b:a 384k -ar 48000 -ac 2 -f ac3 "${OUTDIR}/${NAME}_a$((i + 1)).ac3"
done
ls -la "${OUTDIR}/${NAME}"*
