#!/bin/sh
# 개발 빌드 플레이어 브릿지(Assets/_L4D/Scripts/Core/PlayerBridge.cs)에 명령을 보내고 결과를 출력한다 (최대 60초 대기).
# 플레이어는 -bridge <폴더> 로 실행해야 한다 (Tools/Claude/run_player.sh 가 Temp/PlayerBridge 로 실행).
# usage: Tools/Claude/pb.sh "status" "invoke L4D.DevTools.NetStatus" ...
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
D=${PB_DIR:-$ROOT/Temp/PlayerBridge}
if [ ! -d "$D" ]; then echo "player bridge dir missing ($D) - is the player running with -bridge?"; exit 1; fi
rm -f "$D/result.txt"
printf '%s\n' "$@" > "$D/cmd.tmp" && mv "$D/cmd.tmp" "$D/cmd.txt"
for i in $(seq 1 240); do
  if [ -f "$D/result.txt" ]; then cat "$D/result.txt"; exit 0; fi
  sleep 0.25
done
echo "TIMEOUT waiting for player bridge"
exit 1
