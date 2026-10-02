#!/bin/sh
# Assets/_L4D 런타임+에디터 스크립트를 dotnet 으로 컴파일해 에러/경고만 출력한다.
# 처음 한 번(또는 Unity 가 csproj 를 다시 만든 뒤): powershell -File Tools/Claude/verify/gen.ps1
DIR=$(cd "$(dirname "$0")" && pwd)
if [ ! -f "$DIR/L4DEditor/L4DEditor.csproj" ]; then echo "run gen.ps1 first: powershell -File \"$DIR/gen.ps1\""; exit 1; fi
cd "$DIR/L4DEditor" || exit 1
dotnet build -nologo -v q -clp:NoSummary 2>&1 | grep -E "error|warning CS" | grep -v "MSB3277" | sed 's#.*\\Assets\\#Assets\\#' | sort -u
echo "build exit: done"
