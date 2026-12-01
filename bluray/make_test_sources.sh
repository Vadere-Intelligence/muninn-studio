#!/usr/bin/env bash
# Generates the synthetic test sources for the Blu-ray authoring evaluation.
# No real media is needed. Output goes to ${WORK}/src (default: ../../photostory-tools/work/src),
# never to /tmp (RAM).
#
#   title 1 "Viaje": 60 s, test pattern with moving elements, audio 1 = 440 Hz ("Musica"), audio 2 = 880 Hz ("Original")
#   title 2 "Boda":  45 s, SMPTE bars with a clock,           audio 1 = 330 Hz ("Musica"), audio 2 = 660 Hz ("Original")
#   menu background (still) and a looping motion background (6 s)
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
WORK="${WORK:-${HERE}/../../photostory-tools/work}"
SRC="${WORK}/src"
FONT="${FONT:-/usr/share/fonts/noto/NotoSans-Bold.ttf}"
mkdir -p "${SRC}"

FPS="24000/1001"
SIZE="1920x1080"

# make_title <name> <duration> <video lavfi source> <label> <freq audio 1> <freq audio 2>
make_title() {
  local name="$1" dur="$2" vsrc="$3" label="$4" f1="$5" f2="$6"
  ffmpeg -hide_banner -loglevel error -y \
    -f lavfi -i "${vsrc}=size=${SIZE}:rate=${FPS}:duration=${dur}" \
    -f lavfi -i "sine=frequency=${f1}:sample_rate=48000:duration=${dur}" \
    -f lavfi -i "sine=frequency=${f2}:sample_rate=48000:duration=${dur}" \
    -filter_complex "[0:v]drawtext=fontfile=${FONT}:text='${label}':fontsize=160:fontcolor=white:box=1:boxcolor=black@0.6:boxborderw=24:x=(w-text_w)/2:y=(h-text_h)/2,drawtext=fontfile=${FONT}:text='%{pts\\:hms}':fontsize=64:fontcolor=yellow:box=1:boxcolor=black@0.6:x=40:y=40[v]" \
    -map "[v]" -map 1:a -map 2:a \
    -c:v libx264 -preset veryfast -crf 12 -pix_fmt yuv420p \
    -c:a pcm_s16le -ac:a 2 \
    -metadata:s:a:0 language=spa -metadata:s:a:0 title="Musica" \
    -metadata:s:a:1 language=spa -metadata:s:a:1 title="Original" \
    "${SRC}/${name}.mkv"
}

make_title viaje 60 testsrc2   "VIAJE" 440 880
make_title boda  45 smptebars  "BODA"  330 660

# Menu background still: dark gradient with a title, buttons are drawn by the authoring tool.
ffmpeg -hide_banner -loglevel error -y \
  -f lavfi -i "gradients=size=${SIZE}:rate=1:duration=1:c0=0x101030:c1=0x303070:x0=0:y0=0:x1=1920:y1=1080" \
  -vf "drawtext=fontfile=${FONT}:text='Photostory test disc':fontsize=96:fontcolor=white:x=(w-text_w)/2:y=120" \
  -frames:v 1 "${SRC}/menu_bg.png"

# Motion background (silent, 6 s loop) for tools that accept video menus.
ffmpeg -hide_banner -loglevel error -y \
  -f lavfi -i "gradients=size=${SIZE}:rate=${FPS}:duration=6:speed=0.05:c0=0x101030:c1=0x703030" \
  -vf "drawtext=fontfile=${FONT}:text='Photostory test disc':fontsize=96:fontcolor=white:x=(w-text_w)/2:y=120" \
  -c:v libx264 -preset veryfast -crf 14 -pix_fmt yuv420p "${SRC}/menu_bg.mkv"

echo "Sources in ${SRC}"
ls -la "${SRC}"
