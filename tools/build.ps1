# Builds a board's firmware: dotnet build (Release), then ChipSharp's compiler for the board's target. Needs the local
# chipsharp tool (tools\setup-chipsharp.ps1) built from the ChipSharp checkout the projects reference.
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1                         the classic ESP32 (esp32-devkitc)
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Board pico            the Pico (RP2040), the PC on its USB (pico-usb)
#   powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Board rp2350-zero     the RP2350-Zero, on its USB (rp2350-zero-usb)
#   ... -Board pico -Link uart       the PC on UART0 through a USB-UART adapter (targets pico, rp2350-zero)
#   ... -Board pico -Sense ads1115   VDD and VPP measured with an ADS1115 instead of the chip's ADC
# Output: artifacts\<target>\ (the ESP32: PadaukProgrammer.Esp32.rom.bin at 0x1000; the RP2s: a .uf2).
param(
    [ValidateSet("esp32", "pico", "rp2350-zero")][string]$Board = "esp32",
    [ValidateSet("usb", "uart")][string]$Link = "usb",
    [ValidateSet("adc", "ads1115")][string]$Sense = "adc"
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsharp = Join-Path $repo ".tools\chipsharp\chipsharp.exe"
if (-not (Test-Path $chipsharp)) { throw "No local chipsharp: run tools\setup-chipsharp.ps1 first." }

switch ($Board) {
    "esp32" { $project = "PadaukProgrammer.Esp32"; $target = "esp32-devkitc"; $properties = @() }
    "pico" { $project = "PadaukProgrammer.Pico"; $target = if ($Link -eq "usb") { "pico-usb" } else { "pico" } }
    "rp2350-zero" { $project = "PadaukProgrammer.Rp2350Zero"; $target = if ($Link -eq "usb") { "rp2350-zero-usb" } else { "rp2350-zero" } }
}
if ($Board -ne "esp32") { $properties = @("-p:Link=$Link", "-p:Sense=$Sense") }

dotnet build (Join-Path $repo "src\$project") -c Release -nologo @properties
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$dll = Join-Path $repo "src\$project\bin\Release\net10.0\$project.dll"
& $chipsharp build $dll -t $target -o (Join-Path $repo "artifacts\$target")
exit $LASTEXITCODE
