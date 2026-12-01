#!/usr/bin/env bash
# Non-interactive checks of a BDMV folder or ISO, without hardware.
#   1. structure listing (an ISO is loop-mounted read-only with udisksctl, no sudo needed)
#   2. bd_info and bd_list_titles (libbluray): HDMV/BD-J, titles, chapters, streams
#   3. mpv bd:// opens the disc and plays a few seconds (chapters and track list are printed)
# Usage: verify_disc.sh <iso|folder>
set -uo pipefail

DISC="$(realpath "$1")"
LOOP=""
ROOT="${DISC}"
if [[ -f "${DISC}" ]]; then
  LOOP="$(udisksctl loop-setup -r -f "${DISC}" | grep -o '/dev/loop[0-9]*')"
  ROOT="$(udisksctl mount -b "${LOOP}" | sed 's/.* at //; s/\.$//')"
fi

echo "== structure (${ROOT})"
(cd "${ROOT}" && find . -type f -printf '%8s  %p\n' | sort -k2 | grep -v BACKUP)

echo "== bd_info"
bd_info "${DISC}" 2>&1 | sed -n 2,9p

echo "== bd_list_titles"
bd_list_titles "${DISC}" 2>&1

echo "== mpv bd:// (first play, 3 s)"
mpv bd:// --bluray-device="${DISC}" --vo=null --ao=null --length=3 \
  --term-playing-msg='chapters=${=chapters}\n${track-list}' 2>&1 | grep -vE "^\[(cplayer|osd|ao|vo)" | head -30

if [[ -n "${LOOP}" ]]; then
  udisksctl unmount -b "${LOOP}" > /dev/null
  udisksctl loop-delete -b "${LOOP}"
fi
