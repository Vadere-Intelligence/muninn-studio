#!/usr/bin/env bash
# Builds the test disc with all three tools and verifies each result.
# Prerequisites (outside the repo, in ../../photostory-tools): tsMuxer fork built (bin/tsMuxeR), bdmvauthor built
# (build/bdmvauthor-cli), OpenBDAuth clone + obda-venv-lite (Pillow only). See EVALUATION.md, "Reproducir".
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
TOOLS="${TOOLS:-${HERE}/../../photostory-tools}"
WORK="${WORK:-${TOOLS}/work}"
OBDA="${OBDA:-${TOOLS}/OpenBDAuth}"
export TOOLS WORK OBDA

"${HERE}/make_test_sources.sh"
"${HERE}/tsmuxer/build_disc.sh"
"${HERE}/bdmvauthor/build_disc.sh"
"${HERE}/openbdauth/build_disc.sh"

for iso in "${WORK}/out/tsmuxer/disc.iso" "${WORK}/out/bdmvauthor/disc.iso" "${WORK}/out/openbdauth/iso/PHOTOSTORY_TEST.iso"; do
  echo "################ ${iso}"
  "${HERE}/verify_disc.sh" "${iso}"
  python3 "${HERE}/simulate_clicks.py" "${OBDA}" "${iso}" | head -40
done
