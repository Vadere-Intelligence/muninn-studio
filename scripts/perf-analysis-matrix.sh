#!/usr/bin/env bash
# Runs the analysis benchmark for a list of sizes with the given CLI build: cold (new cache), warm (same cache), incremental (cache + 5 % new files).
#   scripts/perf-analysis-matrix.sh <label> <cli-dir> <size> [<size> ...]       fixtures are read from ~/projects/photostory-scale/<size>
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
scale="${PERF_SCALE:-$HOME/projects/photostory-scale}"
label="$1"
cli="$2"
shift 2
for size in "$@"; do
  cache="$scale/cache-$label-$size"
  rm -rf "$cache"
  echo "=== $label $size cold"
  PERF_OUT="$scale/an-$label-$size.json" "$here/perf-analyze.sh" "$scale/$size" "$cache" "$cli" 2>&1 | grep -E "stages|photos=|elapsed|wall|peak|gpu_util|hashing|photos:"
  echo "=== $label $size warm"
  PERF_OUT="$scale/an-$label-$size-warm.json" "$here/perf-analyze.sh" "$scale/$size" "$cache" "$cli" 2>&1 | grep -E "stages|photos=|elapsed|wall|peak|gpu_util|hashing|photos:"
done
