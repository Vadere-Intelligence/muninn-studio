#!/usr/bin/env bash
# Regression pass for lot 4: own flow, then the earlier lots' flows (project from the media folder, edits, export, text) on the merged build.
set -u
cd "$(dirname "$0")/../.."
OUT=${OUT:-$HOME/projects/photostory/out/review/lot4}
LOG=${LOG:-$OUT/logs}
mkdir -p "$LOG"
node app/scripts/review-lot4.mjs --out "$OUT" > "$LOG/lot4.log" 2>&1; echo "lot4 exit $?" >> "$LOG/summary.txt"
node app/scripts/review-lot1.mjs --only project,export --out "$OUT/regression-lot1" > "$LOG/lot1.log" 2>&1; echo "lot1 exit $?" >> "$LOG/summary.txt"
node app/scripts/review-lot2.mjs --only text --out "$OUT/regression-lot2" > "$LOG/lot2.log" 2>&1; echo "lot2 exit $?" >> "$LOG/summary.txt"
node app/scripts/review-lot3.mjs --only filters,film --out "$OUT/regression-lot3" > "$LOG/lot3.log" 2>&1; echo "lot3 exit $?" >> "$LOG/summary.txt"
echo finished >> "$LOG/summary.txt"
