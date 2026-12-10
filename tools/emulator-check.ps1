# Runs the classic ESP32 firmware in ChipSharp's simulator (chipsim esp32, from tools\setup-chipsharp.ps1) and checks
# its answers byte for byte, as easypdkprog would see them on the serial port: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      (after tools\build.ps1)
# What it sends to UART0 (simulated time) and what must come back:
#   150 ms  'I'            -> 'A', 45, 0, "FREE-PDK EASY PROG - HW:9.1 SW:0.1 PROTO:1.3\n"
#   200 ms  'L' 0x05       -> 'A', 0, 0             (and LED 1 on GPIO4 and LED 3 on GPIO17 high)
#   250 ms  'B'            -> 'A', 1, 0, 1          (the button on GPIO13 pressed: low from 240 ms)
#   300 ms  'L' 5 + 2 bytes, then a pause; 340 ms 'I' -> the half frame dropped, the version again
#   400 ms  'R' (no payload) -> 'A', 2, 0, 0xFF, 0xFF  (not in step 1: "FPDK_ERROR: unknown")
#   450 ms  'Y'            -> 'E', 0, 0
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsim = Join-Path $repo ".tools\chipsim\chipsim.exe"
$image = Join-Path $repo "artifacts\esp32-devkitc\PadaukProgrammer.Esp32.rom.bin"
$out = Join-Path $repo "artifacts\emulator"
New-Item -ItemType Directory -Force $out | Out-Null
$uart = Join-Path $out "uart0.bin"
$log = Join-Path $out "chipsim.log"

& $chipsim esp32 $image --ms 500 --uart0 $uart `
    --send 'UART0=I\x00@150ms' `
    --send 'UART0=L\x01\x05@200ms' `
    --input GPIO13=low@240ms --send 'UART0=B\x00@250ms' `
    --send 'UART0=L\x05\xaa\xbb@300ms' --send 'UART0=I\x00@340ms' `
    --send 'UART0=R\x00@400ms' `
    --send 'UART0=Y\x00@450ms' *> $log
if ($LASTEXITCODE -ne 0) { Get-Content $log; throw "chipsim failed ($LASTEXITCODE)" }

$version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.1 PROTO:1.3`n")
$expected = [Collections.Generic.List[byte]]::new()
$expected.AddRange([byte[]](0x41, $version.Length, 0)); $expected.AddRange($version)
$expected.AddRange([byte[]](0x41, 0, 0))
$expected.AddRange([byte[]](0x41, 1, 0, 1))
$expected.AddRange([byte[]](0x41, $version.Length, 0)); $expected.AddRange($version)
$expected.AddRange([byte[]](0x41, 2, 0, 0xFF, 0xFF))
$expected.AddRange([byte[]](0x45, 0, 0))
$actual = [IO.File]::ReadAllBytes($uart)

$hex = { param($b) ($b | ForEach-Object { $_.ToString("X2") }) -join " " }
if ($actual.Length -ne $expected.Count -or -not [Linq.Enumerable]::SequenceEqual([byte[]]$actual, [byte[]]$expected.ToArray())) {
    Write-Host "expected: $(& $hex $expected)"
    Write-Host "actual:   $(& $hex $actual)"
    throw "UART0's bytes differ"
}
$log = Get-Content $log
foreach ($line in "GPIO4 high", "GPIO17 high") {
    if (-not ($log | Where-Object { $_ -match "\] $line$" -and [double]($_ -replace '^\[\s*([0-9.]+) ms\].*$', '$1') -ge 200 })) {
        throw "no '$line' after 'L' 0x05"
    }
}
$answered = ($log | Where-Object { $_ -match "UART0: .*FREE-PDK" } | Select-Object -First 1) -replace "[^\x20-\x7e]", "."
Write-Host "OK: $($actual.Length) bytes on UART0, byte for byte as expected; LEDs 1 and 3 lit by 'L'."
Write-Host "    first version answer: $answered (the request came at 150.000 ms; the reply's 48 bytes take 4.2 ms at 115200)"
