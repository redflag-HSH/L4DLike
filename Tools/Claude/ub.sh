#!/bin/sh
# Unity 에디터 브릿지(Assets/_L4D/Editor/ClaudeBridge.cs)에 명령을 보내고 결과를 출력한다 (최대 60초 대기).
# usage: Tools/Claude/ub.sh "status" "menu L4DLike/Build Campaign" "invoke L4D.DevTools.Report" ...
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
D=$ROOT/Temp/ClaudeBridge
if [ ! -d "$D" ]; then echo "bridge dir missing ($D) - is Unity open with this project?"; exit 1; fi
rm -f "$D/result.txt"
printf '%s\n' "$@" > "$D/cmd.tmp" && mv "$D/cmd.tmp" "$D/cmd.txt"
for i in $(seq 1 240); do
  if [ -f "$D/result.txt" ]; then cat "$D/result.txt"; exit 0; fi
  sleep 0.25
done
echo "TIMEOUT waiting for bridge"
exit 1
