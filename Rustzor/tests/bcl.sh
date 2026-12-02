#!/usr/bin/env bash
# The same program on .NET and on rustzor.wasm with the class library parts of
# src/Bcl: the output has to be identical. Run scripts/build-runtime.sh first.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
OUT=artifacts/bcl
mkdir -p "$OUT"
dotnet build tests/BclCheck -c Release -v q -nologo
APP=tests/BclCheck/bin/Release/net10.0/BclCheck.dll
export TZ=UTC
DOTNET_SYSTEM_GLOBALIZATION_PREDEFINED_CULTURES_ONLY=false dotnet "$APP" | tr -d '\r' > "$OUT/dotnet.txt"
# In the order the bundler would load them: what uses a type after what has it.
BCL=src/Rustzor.Sdk/runtime/bcl
LIBS=("$BCL"/RustBCL.*.dll src/Rustzor.Core/bin/Release/net10.0/Rustzor.Core.dll
  "$BCL"/Rustzor.Bcl.{Annotations,Expressions,Json,Http}.dll)
node tests/node/run-dll.mjs src/Rustzor.Sdk/runtime/rustzor.wasm "${LIBS[@]}" "$APP" > "$OUT/rustzor.txt"
if diff --strip-trailing-cr "$OUT/dotnet.txt" "$OUT/rustzor.txt"; then
  echo "bcl: $(wc -l < "$OUT/dotnet.txt") lines, identical on .NET and Rustzor"
else
  echo "bcl: the outputs differ (< .NET, > Rustzor)" >&2
  exit 1
fi
