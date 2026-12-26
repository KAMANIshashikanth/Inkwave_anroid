#!/usr/bin/env bash
# Record the graphics pipelines Color Splash creates on a USB phone (Core/PsoWarmup.cs): one autopilot run per argument
# set with -smoketest-trace, the .graphicsstate files pulled to Builds/Pso/. Copy the ones to ship into
# Assets/_Game/Resources/Pso/ (the game warms every file there up behind the title screen).
# usage: Tools/phone-trace.sh SERIAL "<unity args for run 1>" ["<unity args for run 2>" …]
#   e.g. Tools/phone-trace.sh FMA6GMKN7DEMKB5H "-smoketest-rotate 13 -smoketest-roster random -smoketest-seconds 40"
export MSYS_NO_PATHCONV=1
D=$1; shift
P=com.zoiko.colorsplash; A=$P/com.unity3d.player.UnityPlayerGameActivity
F=/storage/emulated/0/Android/data/$P/files
OUT="$(dirname "$0")/../Builds/Pso"
mkdir -p "$OUT"
adb -s $D shell svc power stayon true
k=0
for args in "$@"; do
  k=$((k + 1))
  if ! timeout 60 adb -s $D wait-for-device; then echo "run $k NO DEVICE (stopped)"; exit 1; fi
  adb -s $D shell am force-stop $P
  adb -s $D shell "rm -f $F/*.png $F/summary.txt $F/*.graphicsstate"
  adb -s $D shell input keyevent KEYCODE_WAKEUP
  adb -s $D shell am start -n $A -e unity "'-smoketest -smoketest-trace $args'" > /dev/null
  verdict="TIMEOUT"
  for i in $(seq 1 400); do
    sleep 3
    v=$(adb -s $D shell "grep -E '^(PASS|FAIL)' $F/summary.txt 2>/dev/null" | tail -1 | tr -d '\r')
    if [ -n "$v" ]; then verdict=$v; break; fi
  done
  sleep 2
  for f in $(adb -s $D shell "ls $F" | tr -d '\r' | grep '\.graphicsstate$'); do adb -s $D pull "$F/$f" "$OUT/run${k}_$f" > /dev/null 2>&1; done
  adb -s $D pull $F/summary.txt "$OUT/run${k}_summary.txt" > /dev/null 2>&1
  echo "run $k $verdict | $(grep -h '^trace' "$OUT/run${k}_summary.txt" 2>/dev/null)"
done
adb -s $D shell am force-stop $P
adb -s $D shell svc power stayon false
