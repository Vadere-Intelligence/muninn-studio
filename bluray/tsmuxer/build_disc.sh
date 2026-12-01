#!/usr/bin/env bash
# tsMuxer (teaching-droid fork): muxes titles into a BDMV folder and an ISO. No menus.
# One run = one playlist/title. A second title is added into the existing folder with --mplsOffset/--m2tsOffset.
# Without a menu the disc plays only the first-play title; the others are reachable only through the player's
# title/playlist list (the same trick the other two tools use internally, they add the menu on top).
# Usage: build_disc.sh            (both titles: Viaje + Boda, folder + ISO)
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TOOLS="${TOOLS:-${HERE}/../../../photostory-tools}"
WORK="${WORK:-${TOOLS}/work}"
TSMUXER="${TSMUXER:-${TOOLS}/tsMuxer/bin/tsMuxeR}"
OUT="${WORK}/out/tsmuxer"
mkdir -p "${OUT}"
rm -rf "${OUT}/bdmv" "${OUT}/disc.iso"

# Encoded streams are produced once with ../encode_bd.sh
for name in viaje boda; do
  if [[ ! -f "${WORK}/enc/${name}.264" ]]; then
    "${HERE}/../encode_bd.sh" "${WORK}/src/${name}.mkv" "${WORK}/enc" "${name}"
  fi
done

# mux_title <name> <chapters> <offset> <output> [extra MUXOPT]
mux_title() {
  local name="$1" chapters="$2" offset="$3" output="$4"
  cat > "${OUT}/${name}.meta" <<META
MUXOPT --blu-ray --custom-chapters=${chapters} --label=PHOTOSTORY_TEST --mplsOffset=${offset} --m2tsOffset=${offset}
V_MPEG4/ISO/AVC, ${WORK}/enc/${name}.264, fps=23.976, insertSEI, contSPS
A_AC3, ${WORK}/enc/${name}_a1.ac3, lang=spa
A_AC3, ${WORK}/enc/${name}_a2.ac3, lang=spa
META
  "${TSMUXER}" "${OUT}/${name}.meta" "${output}"
}

mux_title viaje "00:00:15;00:00:30;00:00:45" 0 "${OUT}/bdmv"
mux_title boda "00:00:15;00:00:30" 1 "${OUT}/bdmv"      # added to the existing folder

# ISO from the finished folder (tsMuxer fork feature)
"${TSMUXER}" --bdmv-to-iso "${OUT}/bdmv/BDMV" "${OUT}/disc.iso" --label=PHOTOSTORY_TEST 2>&1 | tail -3 || true
find "${OUT}/bdmv" -type f -not -path '*/BACKUP/*' | sort
ls -la "${OUT}/disc.iso"
