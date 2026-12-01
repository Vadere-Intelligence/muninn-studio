#!/usr/bin/env bash
# OpenBDAuth: 2 titles, chapters, 2 audio tracks per title, HDMV menus with thumbnail chapter menu.
# Generates the project JSON with OpenBDAuth's own model, exports a BDMV folder and an ISO headlessly,
# then runs the built-in disc simulator.
# Needs: ../encode_bd.sh outputs, tsMuxeR on PATH, a venv with only Pillow (PySide6 is not needed for headless export; see EVALUATION.md).
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TOOLS="${TOOLS:-${HERE}/../../../photostory-tools}"
WORK="${WORK:-${TOOLS}/work}"
OBDA="${OBDA:-${TOOLS}/OpenBDAuth}"
PY="${PY:-${TOOLS}/obda-venv-lite/bin/python}"
OUT="${OUT:-${WORK}/out/openbdauth}"
# The fork (4.0.0) rejects the "--demux --blu-ray" meta line OpenBDAuth writes for menu clips (it then falls back to
# ffmpeg). Upstream 2.7.0 (what OpenBDAuth ships) accepts it: TSMUXER_DIR=.../tsmuxer-2.7.0-upstream
export PATH="${TSMUXER_DIR:-${TOOLS}/tsMuxer/bin}:${PATH}"
export QT_QPA_PLATFORM=offscreen

for name in viaje boda; do
  if [[ ! -f "${WORK}/enc/${name}.264" ]]; then
    "${HERE}/../encode_bd.sh" "${WORK}/src/${name}.mkv" "${WORK}/enc" "${name}"
  fi
done

rm -rf "${OUT}"
mkdir -p "${OUT}"
"${PY}" "${HERE}/make_project.py" "${OBDA}" "${WORK}" "${OUT}/disc.obdproj.json"
"${PY}" "${HERE}/export_project.py" "${OBDA}" "${OUT}/disc.obdproj.json" "${OUT}/folder" folder
"${PY}" "${HERE}/export_project.py" "${OBDA}" "${OUT}/disc.obdproj.json" "${OUT}/iso" iso
"${PY}" -I "${OBDA}/tools/simulate_disc.py" "${OUT}/iso/"*.iso --tv 2d || true
