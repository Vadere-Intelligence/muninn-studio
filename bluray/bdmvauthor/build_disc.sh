#!/usr/bin/env bash
# bdmvauthor (blenheimears): 2 titles, chapters every 15 s, 2 audio tracks per title, HDMV menus.
# Menu tree:
#   Main:      Play all | Viaje | Boda | Chapters -> | Audio ->
#   Chapters:  Viaje 1..4 | Boda 1..3  (thumbnail buttons)  | Back (automatic)
#   Audio:     Viaje Musica | Viaje Original | Boda Musica | Boda Original | Back (automatic)
# NOTE: --chapters-every 15s adds a last chapter exactly at the end of the title (60 s / 45 s); explicit
# --chapters-manual lists avoid that.
# Usage: build_disc.sh        (outputs ISO to ${WORK}/out/bdmvauthor/disc.iso and keeps the BDMV tree)
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TOOLS="${TOOLS:-${HERE}/../../../photostory-tools}"
WORK="${WORK:-${TOOLS}/work}"
CLI="${CLI:-${TOOLS}/bdmvauthor/build/bdmvauthor-cli}"
OUT="${WORK}/out/bdmvauthor"
SRC="${WORK}/src"
THUMBS="${WORK}/thumbs"
mkdir -p "${OUT}" "${THUMBS}"

# Chapter thumbnails (320x180) taken from the sources, one per chapter start.
thumb() {
  local name="$1" t="$2" idx="$3"
  ffmpeg -hide_banner -loglevel error -y -ss "${t}" -i "${SRC}/${name}.mkv" -frames:v 1 \
    -vf "scale=320:180" "${THUMBS}/${name}_${idx}.png"
}
for i in 0 1 2 3; do thumb viaje $((i * 15 + 1)) "${i}"; done
for i in 0 1 2; do thumb boda $((i * 15 + 1)) "${i}"; done


# Main menu layout. The CLI lays out the buttons added with --title-button / --menu-link in a vertical list
# (y = 600 + 180 * n on the 3840x2160 design canvas) and then adds the default one-per-title buttons from the
# same origin, so they overlap. --button-style N (N = title number) is the only per-button control the CLI has:
# it moves the default title buttons below the list and turns them into thumbnail buttons.
MAIN_ARGS=(
  --button-style 1 --button-image "${THUMBS}/viaje_0.png" --button-x 1240 --button-y 1200 --button-width 640 --button-height 360
  --button-style 2 --button-image "${THUMBS}/boda_0.png" --button-x 1960 --button-y 1200 --button-width 640 --button-height 360
)


rm -rf "${OUT}/disc.iso" "${OUT}/work"
"${CLI}" -o "${OUT}/disc.iso" --label PHOTOSTORY_TEST \
  --keep-work --work "${OUT}/work" --no-cache \
  --menu-background "${SRC}/menu_bg.png" --menu-name "Main" \
  --video-codec x264 --video-maxrate 25000 --audio-codec ac3 --audio-bitrate 384 \
  --chapters-manual 15,30,45 "${SRC}/viaje.mkv" \
  --chapters-manual 15,30 "${SRC}/boda.mkv" \
  --title-button 1 "Play all" --button-action-title 2 \
  --submenu chapters --menu-name "Chapters" \
    --title-button-chapter 1 1 "Viaje 1" --title-button-chapter 1 2 "Viaje 2" \
    --title-button-chapter 1 3 "Viaje 3" --title-button-chapter 1 4 "Viaje 4" \
    --title-button-chapter 2 1 "Boda 1" --title-button-chapter 2 2 "Boda 2" --title-button-chapter 2 3 "Boda 3" \
  --end-submenu \
  --submenu audio --menu-name "Audio" \
    --audio-button 1 1 "Viaje: Musica" --button-action-menu audio \
    --audio-button 1 2 "Viaje: Original" --button-action-menu audio \
    --audio-button 2 1 "Boda: Musica" --button-action-menu audio \
    --audio-button 2 2 "Boda: Original" --button-action-menu audio \
  --end-submenu \
  "${MAIN_ARGS[@]}" \
  "$@"
ls -la "${OUT}"
