#!/usr/bin/env bash
# Starts a built "Ghost Pen.app" on a Mac without a tablet and checks the basics: it starts, draws the pen,
# shows the settings window, runs the overlay, registers the shortcut and the pen event monitors.
# It cannot check pen input itself; that needs a person with a tablet.
# Usage: scripts/smoke-macos.sh "<path>/Ghost Pen.app" <output folder>
set -uo pipefail
APP="$1"; OUT="$2"
mkdir -p "$OUT"
BIN="$APP/Contents/MacOS/GhostPen"
LOG="$HOME/Library/Application Support/Ghost Pen/ghost-pen.log"
fail=0

# run <seconds> <name> <command...>: runs the command, stops it after <seconds>, keeps and prints the log.
run() {
  local secs=$1 name=$2; shift 2
  echo "::group::$name"
  "$@" &
  local pid=$! i=0
  while kill -0 "$pid" 2>/dev/null && [ "$i" -lt "$secs" ]; do sleep 1; i=$((i + 1)); done
  if kill -0 "$pid" 2>/dev/null; then echo "(still running after ${secs}s, stopping it)"; kill "$pid"; sleep 1; kill -9 "$pid" 2>/dev/null; fi
  wait "$pid"; echo "exit code $?"
  cp "$LOG" "$OUT/$name.log" 2>/dev/null
  cat "$LOG" 2>/dev/null
  echo "::endgroup::"
}
check() { if [ "$1" = 0 ]; then echo "OK   $2"; else echo "FAIL $2"; fail=1; fi; }
has() { grep -q "$2" "$OUT/$1.log" 2>/dev/null; check $? "$3"; }

run 60 snapshot "$BIN" --snapshot "$OUT/pen-poses.png"
[ -s "$OUT/pen-poses.png" ]; check $? "draws the pen (--snapshot)"

run 60 settings "$BIN" --uisnapshot "$OUT/settings.png"
[ -s "$OUT/settings.png" ]; check $? "shows the settings window"
run 60 about env GHOSTPEN_PAGE=about "$BIN" --uisnapshot "$OUT/about.png"
[ -s "$OUT/about.png" ]; check $? "shows the About page"

run 40 bench "$BIN" --bench
has bench "bench:" "runs the overlay (--bench)"

run 12 tray "$BIN" --tray
has tray "event monitors: global ok" "pen event monitors installed"
has tray "overlay window: handle ok" "overlay window set up"
has tray "Shortcut .*registered" "show / hide shortcut registered"

exit $fail
