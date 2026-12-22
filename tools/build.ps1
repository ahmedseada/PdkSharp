# Builds a board's firmware: dotnet build (Release), then ChipSharp's compiler for the board's target. Needs the local
# chipsharp tool (tools\setup-chipsharp.ps1) built from the ChipSharp checkout the projects reference.
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1                         the classic ESP32 (esp32-devkitc)
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Board pico            the Pico (RP2040), the PC on its USB (pico-usb)
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Board rp2350-zero     the RP2350-Zero, on its USB (rp2350-zero-usb)
#   ... -Board pico -Link uart       the PC on UART0 through a USB-UART adapter (targets pico, rp2350-zero)
#   ... -Board pico -Sense ads1115   VDD and VPP measured with an ADS1115 instead of the chip's ADC
# Output: artifacts\esp32-devkitc\PdkSharp.Esp32.rom.bin (flashed at 0x1000, no bootloader) and .bin (an ESP-IDF app
# image); the RP2s: artifacts\<target>\PdkSharp.Pico.uf2 or PdkSharp.Rp2350Zero.uf2 (artifacts\<target>-ads1115\ for
# the ADS1115 builds).
param(
    [ValidateSet("esp32", "pico", "rp2350-zero")][string]$Board = "esp32",
    [ValidateSet("usb", "uart")][string]$Link = "usb",
    [ValidateSet("adc", "ads1115")][string]$Sense = "adc"
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsharp = Join-Path $repo ".tools\chipsharp\chipsharp.exe"
if (-not (Test-Path $chipsharp)) { throw "No local chipsharp: run tools\setup-chipsharp.ps1 first." }

$properties = @()
switch ($Board) {
    "esp32" { $project = "PdkSharp.Esp32"; $target = "esp32-devkitc" }
    "pico" { $project = "PdkSharp.Pico"; $target = if ($Link -eq "usb") { "pico-usb" } else { "pico" } }
    "rp2350-zero" { $project = "PdkSharp.Rp2350Zero"; $target = if ($Link -eq "usb") { "rp2350-zero-usb" } else { "rp2350-zero" } }
}
$output = Join-Path $repo "artifacts\$target"
if ($Board -ne "esp32") {
    $properties = @("-p:Link=$Link", "-p:Sense=$Sense")
    if ($Sense -eq "ads1115") { $output = "$output-ads1115" }
}

dotnet build (Join-Path $repo "src\$project") -c Release -nologo @properties
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$dll = Join-Path $repo "src\$project\bin\Release\net10.0\$project.dll"
& $chipsharp build $dll -t $target -o $output
exit $LASTEXITCODE
