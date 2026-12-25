#!/usr/bin/env bash
# Switch modes on a private Xvfb display only. The client stays 320x200 throughout.
set -eu
exec xvfb-run -a -s '-screen 0 1200x900x24 -noreset' bash -euo pipefail -s -- "$@" <<'SCRIPT'
unset WAYLAND_DISPLAY
export XDG_SESSION_TYPE=x11
log=$(mktemp)
client=
trap 'if [[ -n "$client" ]]; then kill "$client" 2>/dev/null || true; fi; cat "$log"; rm -f -- "$log"' EXIT
mode() {
    xrandr --newmode "test-$1" "$2" 1200 1280 1360 1500 900 902 944 1000
    xrandr --addmode screen "test-$1"
    xrandr --output screen --mode "test-$1"
}
expect() {
    for _ in {1..100}; do
        if grep -Fxq "refresh:$1" "$log"; then return; fi
        kill -0 "$client" 2>/dev/null || break
        sleep 0.05
    done
    echo "Did not observe $1 Hz" >&2
    exit 1
}
mode 60 90
timeout 22s "$@" --follow-display > "$log" 2>&1 &
client=$!
expect 60.00
mode 120 180
expect 120.00
mode 144 216
expect 144.00
mode 59.94 89.91
expect 59.94
wait "$client"
client=
grep -q '^PASS X11 FollowDisplay' "$log"
SCRIPT
