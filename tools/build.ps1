# Builds the classic ESP32 firmware: dotnet build (Release), then ChipSharp's compiler for the target esp32-devkitc.
# Needs the local chipsharp tool (tools\setup-chipsharp.ps1) built from the ChipSharp checkout the projects reference.
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1
# Output: artifacts\esp32-devkitc\PadaukProgrammer.Esp32.rom.bin (flashed at 0x1000, no bootloader) and .bin (an
# ESP-IDF app image).
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsharp = Join-Path $repo ".tools\chipsharp\chipsharp.exe"
if (-not (Test-Path $chipsharp)) { throw "No local chipsharp: run tools\setup-chipsharp.ps1 first." }

dotnet build (Join-Path $repo "src\PadaukProgrammer.Esp32") -c Release -nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$dll = Join-Path $repo "src\PadaukProgrammer.Esp32\bin\Release\net10.0\PadaukProgrammer.Esp32.dll"
& $chipsharp build $dll -t esp32-devkitc -o (Join-Path $repo "artifacts\esp32-devkitc")
exit $LASTEXITCODE
