# Build Dynamic Island di Windows.
#   .\build.ps1            -> satu file exe self-contained di .\artifacts\single\DynamicIsland.exe
#   .\build.ps1 -Run       -> build lalu jalankan
# Butuh .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
param([switch]$Run)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

dotnet run --project tests/LogicTests -c Release
if ($LASTEXITCODE -ne 0) { throw "Uji logika gagal" }

dotnet publish src/DynamicIsland/DynamicIsland.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o artifacts/single
if ($LASTEXITCODE -ne 0) { throw "Publish gagal" }

Write-Host "Selesai: artifacts\single\DynamicIsland.exe" -ForegroundColor Green
if ($Run) { Start-Process "artifacts\single\DynamicIsland.exe" }
