#!/usr/bin/env bash
# Frame-time report on a USB phone (the optimisation pass): one -smoketest-perf autopilot match per stage, the summary
# and perf.txt pulled to Builds/PhonePerf/<tag>/<map>-<time>/. Timescale 1 and no screenshots during play, so the
# numbers are what a player sees. The phone's thermal status and battery temperature are logged before each run.
# usage: Tools/phone-perf.sh SERIAL TAG map[:dusk] [map[:dusk] …]
#   env PERF_SECONDS   match length (default 60)      PERF_EXTRA   more Unity args for every run
#   env PERF_COOL      seconds to rest between runs (default 20)
#   env PERF_MAXC      before each run, wait (screen off, up to 15 min) until the CPU sensor is at or below this many
#                      degrees C (default 50): a hot phone throttles, and the numbers would not compare
export MSYS_NO_PATHCONV=1   # (Git Bash: never rewrite the device paths)
D=$1; TAG=$2; shift 2
SEC=${PERF_SECONDS:-60}; COOL=${PERF_COOL:-20}
P=com.zoiko.colorsplash; A=$P/com.unity3d.player.UnityPlayerGameActivity
F=/storage/emulated/0/Android/data/$P/files
OUT="$(dirname "$0")/../Builds/PhonePerf/$TAG"
mkdir -p "$OUT"
adb -s $D shell svc power stayon true
first=1
for spec in "$@"; do
  map=${spec%%:*}; time=day; [ "${spec#*:}" = "dusk" ] && time=dusk
  name="$map-$time"
  if ! timeout 60 adb -s $D wait-for-device; then echo "$name NO DEVICE (stopped)"; exit 1; fi
  adb -s $D shell am force-stop $P
  [ $first = 1 ] || sleep $COOL; first=0
  cpuC() { adb -s $D shell dumpsys thermalservice | grep -A1 'Current temperatures from HAL' | grep -o 'mValue=[0-9.]*' | head -1 | cut -d= -f2 | cut -d. -f1; }
  c=$(cpuC); waited=0
  if [ -n "$c" ] && [ "$c" -gt "${PERF_MAXC:-50}" ]; then
    adb -s $D shell svc power stayon false; adb -s $D shell input keyevent KEYCODE_SLEEP
    while [ -n "$c" ] && [ "$c" -gt "${PERF_MAXC:-50}" ] && [ $waited -lt 900 ]; do sleep 30; waited=$((waited + 30)); c=$(cpuC); done
    adb -s $D shell svc power stayon true
  fi
  adb -s $D shell "rm -f $F/*.png $F/summary.txt $F/perf.txt $F/bench.txt"
  adb -s $D shell input keyevent KEYCODE_WAKEUP
  temp=$(adb -s $D shell dumpsys battery | grep -m1 temperature | tr -d '\r ' | cut -d: -f2)
  therm=$(adb -s $D shell dumpsys thermalservice | grep -m1 "Thermal Status" | tr -d '\r' | sed 's/.*: //')
  therm="$therm cpu ${c}C (cooled ${waited}s)"
  extra=""; [ $time = dusk ] && extra="-smoketest-time dusk"
  adb -s $D shell am start -n $A -e unity "'-smoketest -smoketest-perf -smoketest-map $map $extra -smoketest-seconds $SEC $PERF_EXTRA'" > /dev/null
  verdict="TIMEOUT"
  for i in $(seq 1 $(( (SEC + 300) / 3 ))); do
    sleep 3
    v=$(adb -s $D shell "grep -E '^(PASS|FAIL)' $F/summary.txt 2>/dev/null" | tail -1 | tr -d '\r')
    if [ -n "$v" ]; then verdict=$v; break; fi
  done
  mkdir -p "$OUT/$name"; rm -f "$OUT/$name"/*
  adb -s $D pull $F/summary.txt "$OUT/$name/" > /dev/null 2>&1
  adb -s $D pull $F/perf.txt "$OUT/$name/" > /dev/null 2>&1
  adb -s $D pull $F/bench.txt "$OUT/$name/" > /dev/null 2>&1
  hot=$(adb -s $D shell dumpsys thermalservice | grep -A7 'Current temperatures from HAL' | grep -E 'CPU|SKIN|BATTERY' | sed -E 's/.*mValue=([0-9]+)[^,]*, mType=[0-9]+, mName=([A-Z]+).*/\2 \1C/' | tr '\n' ' ')
  echo "battery ${temp} (x0.1 C), thermal status ${therm} before the run" >> "$OUT/$name/summary.txt"
  echo "after the run: $hot" >> "$OUT/$name/summary.txt"
  echo "$name $verdict | $(grep -h '^perf frames' "$OUT/$name/perf.txt" 2>/dev/null | cut -c1-140) | $(grep -h '^perf timing' "$OUT/$name/perf.txt" 2>/dev/null) | batt ${temp} therm ${therm} | after: $hot"
done
adb -s $D shell am force-stop $P
adb -s $D shell svc power stayon false
