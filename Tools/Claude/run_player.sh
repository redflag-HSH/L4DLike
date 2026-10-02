#!/bin/sh
# 개발 빌드(Builds/Windows/L4DLike.exe)를 창 모드 + 플레이어 브릿지로 백그라운드 실행한다.
# usage: Tools/Claude/run_player.sh [추가 인자...]   예) -l4dclient 127.0.0.1 -l4dname 테스터
#        Tools/Claude/run_player.sh -l4dhost -l4dchapter 1
# 종료: Tools/Claude/pb.sh quit
ROOT=$(cd "$(dirname "$0")/../.." && pwd)
EXE="$ROOT/Builds/Windows/L4DLike.exe"
D="${PB_DIR:-$ROOT/Temp/PlayerBridge}"
if [ ! -f "$EXE" ]; then echo "no build: $EXE (menu L4DLike/Build Player (Windows Dev))"; exit 1; fi
mkdir -p "$D"
rm -f "$D/cmd.txt" "$D/result.txt" "$D/console.log"
WIN_D=$(cygpath -w "$D" 2>/dev/null || echo "$D")
"$EXE" -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$WIN_D\\player.log" -bridge "$WIN_D" "$@" > /dev/null 2>&1 &
echo "started pid=$! bridge=$WIN_D"
