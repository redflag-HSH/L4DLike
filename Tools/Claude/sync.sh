#!/bin/sh
# 플레이 모드 정지 → 에셋 리프레시 → 컴파일/도메인 리로드가 끝날 때까지 대기.
# 스크립트를 고친 뒤 플레이하기 전에 반드시 실행 (플레이 중 핫 리로드는 비직렬화 필드를 null 로 만든다).
V=$(dirname "$0")
ROOT=$(cd "$V/../.." && pwd)
L=$ROOT/Temp/ClaudeBridge/console.log
$V/ub.sh stop >/dev/null
for i in $(seq 1 40); do sleep 0.5; $V/ub.sh status | grep -q "playing=False" && break; done
sleep 1.5
$V/ub.sh clearlog refresh >/dev/null
ok=0; t=0
while [ $t -lt 180 ]; do
  sleep 1; t=$((t+1))
  if grep -q "compile-error" "$L" 2>/dev/null; then echo "COMPILE ERRORS:"; grep "compile-error" "$L"; exit 1; fi
  if $V/ub.sh status | grep -q "compiling=False"; then ok=$((ok+1)); else ok=0; fi
  if [ $ok -ge 3 ] && { grep -q "domain loaded" "$L" || [ $t -ge 8 ]; }; then echo "synced after ${t}s"; exit 0; fi
done
echo "sync timeout"
exit 1
