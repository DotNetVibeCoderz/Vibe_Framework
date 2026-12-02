#!/usr/bin/env bash
# Builds RustNetRuntime for the browser (runtime/rustzor-wasm) and stages it,
# with the JS loader, where the Rustzor SDK packs it from.
#
# usage: bash scripts/build-runtime.sh [--size]
#   --size   optimise for download size (profile wasm-size) instead of speed
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
PROFILE=release
[[ "${1:-}" == "--size" ]] && PROFILE=wasm-size
cargo build -p rustzor-wasm --target wasm32-unknown-unknown --profile "$PROFILE"
OUT="target/wasm32-unknown-unknown/$PROFILE/rustzor_wasm.wasm"
mkdir -p src/Rustzor.Sdk/runtime
cp "$OUT" src/Rustzor.Sdk/runtime/rustzor.wasm
cp js/rustzor.js src/Rustzor.Sdk/runtime/rustzor.js
# How this build lays values out, which the AOT compiler bakes into its code.
node --input-type=module -e '
  const { createRuntime } = await import("./js/rustzor.js");
  const fs = await import("node:fs");
  const rt = await createRuntime(fs.readFileSync("src/Rustzor.Sdk/runtime/rustzor.wasm"), {});
  if (rt.exports.rz_aot_layout() !== 0) throw new Error(rt.result());
  fs.writeFileSync("src/Rustzor.Sdk/runtime/aot-layout.txt", rt.result() + "\n");'
# The parts of the class library written in C#: RustBCL's own (streams,
# immutable and concurrent collections, ObservableCollection), from the runtime
# the workspace is pinned to, and Rustzor's (src/Bcl). They are not embedded in
# rustzor.wasm; the bundler ships the ones an app uses.
BCL=src/Rustzor.Sdk/runtime/bcl
rm -rf "$BCL"
mkdir -p "$BCL"
RUSTBCL="$(cargo metadata --format-version 1 | node -e '
  const meta = JSON.parse(require("fs").readFileSync(0, "utf8"));
  const at = meta.packages.find((p) => p.name === "rustclr-bcl").manifest_path;
  console.log(require("path").dirname(at).replaceAll("\\", "/"));')"
for project in "$RUSTBCL"/managed/RustBCL.*/ src/Bcl/Rustzor.Bcl.*/; do
  name="$(basename "$project")"
  dotnet build "$project" -c Release -v q -nologo -o "target/bcl/$name"
  cp "target/bcl/$name/$name.dll" "$BCL/"
done
ls -la src/Rustzor.Sdk/runtime "$BCL"
