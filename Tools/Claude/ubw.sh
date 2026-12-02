#!/bin/sh
# ub.sh 와 같지만 오래 걸리는 명령(씬 빌드 메뉴 등)을 기다린다. usage: Tools/Claude/ubw.sh <최대 초> "명령"...
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
D=$ROOT/Temp/ClaudeBridge
MAX=$1; shift
if [ ! -d "$D" ]; then echo "bridge dir missing ($D) - is Unity open with this project?"; exit 1; fi
rm -f "$D/result.txt"
printf '%s\n' "$@" > "$D/cmd.tmp" && mv "$D/cmd.tmp" "$D/cmd.txt"
t=0
while [ $t -lt "$MAX" ]; do
  if [ -f "$D/result.txt" ]; then cat "$D/result.txt"; echo "(${t}s)"; exit 0; fi
  sleep 1; t=$((t+1))
done
echo "TIMEOUT waiting for bridge (${MAX}s)"
exit 1
