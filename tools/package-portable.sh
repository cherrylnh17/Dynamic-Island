#!/usr/bin/env bash
# Builds the portable win-x64 copy of Dynamic Island from Linux/macOS.
#
# Layout (clean: only the app at the top, the .NET runtime tucked away):
#   DynamicIsland/
#     DynamicIsland.exe            <- run this
#     DynamicIsland.dll / .deps.json / .runtimeconfig.json
#     runtime/                     <- private .NET 10 runtime (standard dotnet root layout)
#       host/fxr/<ver>/hostfxr.dll
#       shared/Microsoft.NETCore.App/<ver>/...
#       shared/Microsoft.WindowsDesktop.App/<ver>/...
# The apphost is built with AppHostRelativeDotNet=runtime, so it only looks in .\runtime
# and never needs .NET installed on the PC.
#
# Needs:
#   DOTNET       path to a .NET 10 SDK (with Windows packs available)   default: dotnet
#   WIN_RUNTIME  folder of a Windows x64 .NET runtime install, containing
#                shared/Microsoft.NETCore.App/<ver>, shared/Microsoft.WindowsDesktop.App/<ver>
#                and host/fxr/<ver>/hostfxr.dll
#
# On Windows you don't need this script: run build.ps1 (single-file self-contained publish).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
WIN_RUNTIME="${WIN_RUNTIME:?set WIN_RUNTIME to a Windows .NET runtime folder}"
VER="${RUNTIME_VERSION:-10.0.15}"
OUT="${OUT:-$ROOT/artifacts}"
APPDIR="$OUT/DynamicIsland"

rm -rf "$APPDIR"
mkdir -p "$OUT"

"$DOTNET" publish "$ROOT/src/DynamicIsland/DynamicIsland.csproj" -c Release -r win-x64 --self-contained false \
  -p:AppHostRelativeDotNet=runtime -p:DebugType=embedded -o "$APPDIR"

RT="$APPDIR/runtime"
mkdir -p "$RT/host/fxr" "$RT/shared/Microsoft.NETCore.App" "$RT/shared/Microsoft.WindowsDesktop.App"
cp -a "$WIN_RUNTIME/host/fxr/$VER" "$RT/host/fxr/"
cp -a "$WIN_RUNTIME/shared/Microsoft.NETCore.App/$VER" "$RT/shared/Microsoft.NETCore.App/"
cp -a "$WIN_RUNTIME/shared/Microsoft.WindowsDesktop.App/$VER" "$RT/shared/Microsoft.WindowsDesktop.App/"

echo "Portable app: $APPDIR ($(du -sh "$APPDIR" | cut -f1)); top level:"
ls -1 "$APPDIR"
