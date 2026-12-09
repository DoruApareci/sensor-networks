#!/usr/bin/env bash
# Host-side syntax/type check of src/sensor-src (no Arduino toolchain needed).
# Usage: tools/host-check/check.sh <path-to-TinyGPSPlus/src>
#   e.g. tools/host-check/check.sh ~/Documents/Arduino/libraries/TinyGPSPlus/src
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
SRC="$HERE/../../src/sensor-src"
GPS="${1:?path to TinyGPSPlus/src required}"
FLAGS=(-DARDUINO=10819 -std=gnu++17 -Wall -Wextra -Wno-unused-parameter -fsyntax-only
       -I"$HERE/stubs" -I"$GPS" -I"$SRC")
for f in "$SRC"/*.cpp; do echo "check $f"; g++ "${FLAGS[@]}" "$f"; done
echo "check sensor-src.ino"; g++ "${FLAGS[@]}" -x c++ "$SRC/sensor-src.ino"
echo "OK"
