#!/usr/bin/env bash
# Local macOS screenshot QA. Usage: tools/qa/run_mac_qa.sh [outdir] [width] [height]
# Needs the Mac display awake (caffeinate keeps it so); a sleeping display stalls the player with no output.
# Builds a StandaloneOSX player (never iOS) and runs it with -qaShots at a phone aspect ratio.
# Set OFFSCREEN=1 for window-less mode: runs -batchmode (GPU on, no window) and renders to a RenderTexture at
# 1170x2532, so it works with the display off. Default 585x1266 is exactly half of 1170x2532 so it fits a Mac screen; pass 1170 2532 for native size.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/2022.3.62f1/Unity.app/Contents/MacOS/Unity}"
OUT="${1:-$ROOT/build/qa/$(date +%Y%m%d-%H%M%S)}"
W="${2:-585}"; H="${3:-1266}"
APP="$ROOT/build/Mac/OutpostZero.app"
mkdir -p "$OUT"
"$UNITY" -batchmode -nographics -quit -projectPath "$ROOT/unity/OutpostZero" \
  -executeMethod OutpostZero.EditorTools.MacQaBuild.Build -qaBuildPath "$APP" -logFile "$OUT/build.log"
BIN="$(ls "$APP/Contents/MacOS/"* | head -1)"
if [ "${OFFSCREEN:-0}" = "1" ]; then
  W="${2:-1170}"; H="${3:-2532}"
  "$BIN" -batchmode -qaShots -qaOffscreen -qaSize "${W}x${H}" -qaOut "$OUT" ${QA_EXTRA:-} -logFile "$OUT/player.log" &
else
caffeinate -dimsu "$BIN" -screen-width "$W" -screen-height "$H" -screen-fullscreen 0 -qaShots -qaOut "$OUT" ${QA_EXTRA:-} -logFile "$OUT/player.log" &
fi
PID=$!
for _ in $(seq 1 240); do [ -e "$OUT/DONE" ] && break; kill -0 $PID 2>/dev/null || break; sleep 2; done
kill $PID 2>/dev/null || true
echo "QA output: $OUT"; ls "$OUT"
