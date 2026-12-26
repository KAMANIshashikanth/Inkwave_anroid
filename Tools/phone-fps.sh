#!/usr/bin/env bash
# Frame rate of whatever Color Splash shows right now (any build, release included: e.g. the title screen's bot match),
# read from SurfaceFlinger's present timestamps — no game code involved. Prints the average fps, the frame-interval
# percentiles and how many frames took two or more vsyncs.
# usage: Tools/phone-fps.sh SERIAL [seconds=30]
export MSYS_NO_PATHCONV=1
D=$1; SECS=${2:-30}
layer=$(adb -s $D shell dumpsys SurfaceFlinger --list | tr -d '\r' | grep -m1 '^SurfaceView\[com.zoiko.colorsplash.*(BLAST)')
if [ -z "$layer" ]; then echo "no Color Splash surface (is the game on screen?)"; exit 1; fi
tmp=$(mktemp)
end=$(( $(date +%s) + SECS ))
adb -s $D shell dumpsys SurfaceFlinger --latency-clear "'$layer'" > /dev/null
while [ $(date +%s) -lt $end ]; do
  sleep 1
  # rows: desiredPresent actualPresent frameReady (ns); the first line is the refresh period
  adb -s $D shell dumpsys SurfaceFlinger --latency "'$layer'" | tr -d '\r' | tail -n +2 >> "$tmp"
done
awk 'NF == 3 && $2 > 0 && $2 < 9e18 { print $2 }' "$tmp" | sort -n -u | awk -v want="$SECS" '
  { t[n++] = $1 }
  END {
    if (n < 3) { print "too few frames"; exit 1 }
    for (i = 1; i < n; i++) d[i - 1] = (t[i] - t[i - 1]) / 1e6
    m = n - 1; tot = (t[n - 1] - t[0]) / 1e9
    asort(d, s)
    slow = 0; for (i = 1; i <= m; i++) if (s[i] > 20) slow++
    printf "frames %d over %.1f s: %.1f fps  interval ms p50 %.1f  p90 %.1f  p99 %.1f  max %.1f  frames >20 ms %d (%.0f%%)\n", \
      m, tot, m / tot, s[int(m * 0.5) + 1], s[int(m * 0.9) + 1], s[int(m * 0.99) + 1], s[m], slow, 100 * slow / m
  }'
rm -f "$tmp"
