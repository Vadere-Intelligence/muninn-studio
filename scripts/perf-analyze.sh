#!/usr/bin/env bash
# Measures one `muninn analyze` run: wall time, peak RSS of the process, GPU utilisation and swap use while it runs.
#   scripts/perf-analyze.sh <media-folder> <cache-folder> [cli-dir]    (cli-dir: folder with muninn.dll, default src/Muninn.Cli/bin/Release/net10.0)
# The cache folder is created if missing: pass a new one for a cold run, the same one again for a warm run.
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
media="$1"
cache="$2"
cli="${3:-$here/src/Muninn.Cli/bin/Release/net10.0}"
out="${PERF_OUT:-$(dirname "$cache")/analysis-$(basename "$media").json}"
mkdir -p "$cache"
samples="$(mktemp -p "$(dirname "$cache")")"
start=$(date +%s.%N)
dotnet "$cli/muninn.dll" analyze "$media" --out "$out" --cache-dir "$cache" > "$samples.out" 2> "$samples.err" &
pid=$!
peak_kb=0
while kill -0 "$pid" 2>/dev/null; do
  gpu="$(nvidia-smi --query-gpu=utilization.gpu,memory.used --format=csv,noheader,nounits 2>/dev/null | head -1 | tr -d ' ')"
  swap="$(free -m | awk '/Inter|Swap/ {print $3}')"
  mem="$(free -m | awk '/Mem/ {print $3}')"
  echo "$gpu,$swap,$mem" >> "$samples"
  hwm="$(awk '/VmHWM/ {print $2}' "/proc/$pid/status" 2>/dev/null || echo 0)"
  if [ "${hwm:-0}" -gt "$peak_kb" ]; then peak_kb="$hwm"; fi
  sleep 1
done
wait "$pid"
end=$(date +%s.%N)
tail -6 "$samples.out"
grep -E "hashing:|photos:" "$samples.err" | head -3
awk -v s="$start" -v e="$end" 'BEGIN { printf "wall_seconds=%.1f\n", e - s }'
echo "peak_rss_mb=$((peak_kb / 1024))"
awk -F, '{ if ($1+0>mx) mx=$1+0; s+=$1; n++; if ($2+0>mg) mg=$2+0; if ($4+0>mm) mm=$4+0; if ($3+0>sw) sw=$3+0 } END { printf "gpu_util_avg=%.0f%% gpu_util_max=%d%% gpu_mem_max_mb=%d system_mem_max_mb=%d swap_max_mb=%d samples=%d\n", s/n, mx, mg, mm, sw, n }' "$samples"
rm -f "$samples" "$samples.err" "$samples.out"
