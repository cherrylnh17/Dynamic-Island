#!/usr/bin/env bash
# Builds the portable win-x64 Dynamic Island from Linux/macOS as ONE self-contained exe
# (same result as build.ps1 / GitHub Actions on Windows). Nothing else needs to be shipped.
#
# Needs:
#   DOTNET       path to a .NET 10 SDK with the Windows packs     default: dotnet
#   WIN_RUNTIME  folder of a Windows x64 .NET runtime install (shared/Microsoft.NETCore.App/<ver>,
#                shared/Microsoft.WindowsDesktop.App/<ver>, host/fxr/<ver>/hostfxr.dll)
# Without NuGet access, local runtime packs are generated from WIN_RUNTIME first.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
WIN_RUNTIME="${WIN_RUNTIME:?set WIN_RUNTIME to a Windows .NET runtime folder}"
VER="${RUNTIME_VERSION:-10.0.15}"
OUT="${OUT:-$ROOT/artifacts/single}"
PACKS="$(dirname "$(command -v "$DOTNET")")/packs"

python3 "$ROOT/tools/make_runtime_packs.py" "$WIN_RUNTIME" "$PACKS" "$VER"

rm -rf "$OUT"
"$DOTNET" publish "$ROOT/src/DynamicIsland/DynamicIsland.csproj" -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:EnableSingleFileAnalyzer=false -p:DebugType=embedded -o "$OUT"

ls -la "$OUT"
