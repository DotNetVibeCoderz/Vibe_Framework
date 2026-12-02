#!/usr/bin/env bash
# The AOT benchmark on .NET, on rustzor.wasm interpreted, and with its methods
# compiled by Rustzor's AOT compiler: the output has to be identical, and the
# times are printed. Run scripts/build-runtime.sh first, and build
# src/Rustzor.Build -c Release.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
OUT=artifacts/aot
mkdir -p "$OUT"
dotnet build tests/AotBench -c Release -v q -nologo
BIN=tests/AotBench/bin/Release/net10.0
WASM=src/Rustzor.Sdk/runtime/rustzor.wasm
dotnet src/Rustzor.Build/bin/Release/net10.0/Rustzor.Build.dll aot "$BIN" AotBench "$OUT/module" src/Rustzor.Sdk/runtime
# Every compiled method callable from the interpreter: each one is then called
# with the interpreter's arguments, not only the ones the app calls first.
RUSTZOR_AOT_EXPORT_ALL=1 dotnet src/Rustzor.Build/bin/Release/net10.0/Rustzor.Build.dll aot "$BIN" AotBench "$OUT/module-all" src/Rustzor.Sdk/runtime >/dev/null
dotnet "$BIN/AotBench.dll" | tr -d '\r' > "$OUT/dotnet.txt"
status=0
for mode in interpreted aot aot-all; do
  case $mode in
    interpreted) unset RZ_AOT ;;
    aot) export RZ_AOT="$OUT/module" ;;
    aot-all) export RZ_AOT="$OUT/module-all" ;;
  esac
  RZ_STATS=1 node tests/node/run-dll.mjs "$WASM" "$BIN/AotBench.dll" > "$OUT/$mode.txt" 2> "$OUT/$mode.err"
  ms=$(grep -o '"ms":[0-9.]*' "$OUT/$mode.err" | cut -d: -f2)
  if diff --strip-trailing-cr "$OUT/dotnet.txt" "$OUT/$mode.txt" > "$OUT/$mode.diff"; then
    printf 'aot: %-12s identical to .NET  %8.1f ms\n' "$mode" "$ms"
  else
    echo "aot: $mode differs from .NET (< .NET, > Rustzor):" >&2
    cat "$OUT/$mode.diff" "$OUT/$mode.err" >&2
    status=1
  fi
done
exit $status
