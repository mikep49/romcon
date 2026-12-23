#!/bin/bash
# Runs the phone app's own networking code against the real Linux app (see LiveServerTest.kt).
#
#   tests/live.sh <RomCon>       the published program or the AppImage
#
# RomCon runs in dry-run mode with a settings folder of its own, so it controls nothing and changes nothing. It needs a
# display (xvfb-run provides one) and what the Android build needs.
set -euo pipefail

app="$(realpath "$1")"
android="$(cd "$(dirname "$0")/../android" && pwd)"
pid=""
data=""

stop() {
    [ -z "$pid" ] || { kill "$pid" 2>/dev/null && wait "$pid" 2>/dev/null; } || true
    [ -z "$data" ] || rm -rf "$data"
    pid=""
    data=""
}
trap stop EXIT

# run <port> <test>: the test against a RomCon that has just started on that port
run() {
    data="$(mktemp -d)"
    "$app" --dry-run --data-dir "$data" --port "$1" >/dev/null 2>&1 &
    pid=$!
    local pin=""
    for _ in $(seq 100); do
        pin="$(sed -n 's/.*PIN[^0-9]*\([0-9]\{6\}\).*/\1/p' "$data/romcon.log" 2>/dev/null | tail -1 || true)" # no log yet
        [ -z "$pin" ] || break
        sleep 0.2
    done
    if [ -z "$pin" ]; then
        echo "RomCon didn't start pairing. Its log:" >&2
        cat "$data/romcon.log" >&2 || true
        return 1
    fi
    if ! ROMCON_TEST_HOST=127.0.0.1 ROMCON_TEST_PORT="$1" ROMCON_TEST_PIN="$pin" \
        "$android/gradlew" -p "$android" --console=plain testDebugUnitTest --tests "$2"; then
        echo "RomCon's log:" >&2
        tail -50 "$data/romcon.log" >&2
        return 1
    fi
    stop
}

run 50599 'dev.romcon.LiveServerTest'
run 45505 'dev.romcon.LiveServerTest.findsPcThatMovedToFallbackPort'
