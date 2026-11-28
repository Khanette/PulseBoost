# PulseBoost - Single-File Standalone Build Script
$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

dotnet publish "$scriptDir\PulseBoost.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:PublishSingleFile=true `
    -p:PublishTrimmed=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:_RequiresILLinkPack=false `
    -o "$scriptDir\publish"

Write-Host ""
Write-Host "Build complete: $scriptDir\publish\PulseBoost.exe" -ForegroundColor Cyan
