# Runs the classic ESP32 firmware in ChipSharp's simulator (chipsim esp32, from tools\setup-chipsharp.ps1) and checks
# its answers byte for byte, as easypdkprog would see them on the serial port: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      (after tools\build.ps1)
# The sense inputs are fixed voltages (chipsim's --adc): GPIO34 0.188 V and GPIO35 0.6037 V, which the firmware reads
# as VDD 1.98 V and VPP 4.47 V ((volts + 0.142) x 6): just under the probe's 2.0 V and 4.5 V, so its regulation stops
# at its first step there. What it sends to UART0 (simulated time) and what must come back:
#   150 ms  'I'            -> 'A', 45, 0, "FREE-PDK EASY PROG - HW:9.1 SW:0.6 PROTO:1.3\n"
#   200 ms  'L' 0x05       -> 'A', 0, 0             (and LED 1 on GPIO4 and LED 3 on GPIO17 high)
#   250 ms  'B'            -> 'A', 1, 0, 1          (the button on GPIO13 pressed: low from 240 ms)
#   300 ms  'L' 5 + 2 bytes, then a pause; 340 ms 'I' -> the half frame dropped, the version again
#   400 ms  'R' (no payload) -> 'E', 0, 0              (a payload too short: an error frame)
#   450 ms  'Y'            -> 'E', 0, 0
#   500 ms  'U'            -> 'A', 12, 0, 3300, about 1978, about 4473 (mV; the fixed inputs)
#   550 ms  'O' 0 V / 12 V -> 'E', 0, 0             (VPP above the board's 11 V: refused, no DAC above step 0)
#   600 ms  'P'            -> 'A', 16, 0, 0, 4500, 2000, 0  (an empty socket: nothing found)
# and in chipsim's log: 'P' tries a flash IC, then the three OTP kinds, each time VPP's DAC (GPIO25) up before VDD's
# (GPIO26) and VDD's to 0 before VPP's; it clocks 261 rising edges on GPIO18 (flash: the key, the 16-bit answer, one
# more: 49; OTP1_2 and OTP2_2: the key and 2 x 16 + 12 bits: 76 each; OTP2_1: the key and 16 + 12: 60); no DAC moves
# for the refused 'O'.
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsim = Join-Path $repo ".tools\chipsim\chipsim.exe"
$image = Join-Path $repo "artifacts\esp32-devkitc\PadaukProgrammer.Esp32.rom.bin"
$out = Join-Path $repo "artifacts\emulator"
New-Item -ItemType Directory -Force $out | Out-Null
$uart = Join-Path $out "uart0.bin"
$logFile = Join-Path $out "chipsim.log"

& $chipsim esp32 $image --ms 700 --uart0 $uart --adc 'GPIO34=0.188V' --adc 'GPIO35=0.6037V' `
    --send 'UART0=I\x00@150ms' `
    --send 'UART0=L\x01\x05@200ms' `
    --input GPIO13=low@240ms --send 'UART0=B\x00@250ms' `
    --send 'UART0=L\x05\xaa\xbb@300ms' --send 'UART0=I\x00@340ms' `
    --send 'UART0=R\x00@400ms' `
    --send 'UART0=Y\x00@450ms' `
    --send 'UART0=U\x00@500ms' `
    --send 'UART0=O\x08\x00\x00\x00\x00\xe0\x2e\x00\x00@550ms' `
    --send 'UART0=P\x00@600ms' *> $logFile
if ($LASTEXITCODE -ne 0) { Get-Content $logFile; throw "chipsim failed ($LASTEXITCODE)" }

$hex = { param($b) ($b | ForEach-Object { $_.ToString("X2") }) -join " " }
$actual = [IO.File]::ReadAllBytes($uart)
$version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.6 PROTO:1.3`n")

# the bytes up to 'U''s answer, exactly
$expected = [Collections.Generic.List[byte]]::new()
$expected.AddRange([byte[]](0x41, $version.Length, 0)); $expected.AddRange($version)
$expected.AddRange([byte[]](0x41, 0, 0))
$expected.AddRange([byte[]](0x41, 1, 0, 1))
$expected.AddRange([byte[]](0x41, $version.Length, 0)); $expected.AddRange($version)
$expected.AddRange([byte[]](0x45, 0, 0))
$expected.AddRange([byte[]](0x45, 0, 0))
$head = $expected.Count
if ($actual.Length -lt $head -or -not [Linq.Enumerable]::SequenceEqual([byte[]]$actual[0..($head - 1)], [byte[]]$expected.ToArray())) {
    Write-Host "expected: $(& $hex $expected)"
    Write-Host "actual:   $(& $hex $actual)"
    throw "UART0's bytes differ"
}

# 'U': the reference exactly, VDD and VPP within 15 mV of what the fixed inputs read as
$u = $actual[$head..($head + 14)]
if ($u[0] -ne 0x41 -or $u[1] -ne 12 -or $u[2] -ne 0) { throw "'U' answered $(& $hex $u)" }
$reference = [BitConverter]::ToUInt32([byte[]]$u, 3); $vdd = [BitConverter]::ToUInt32([byte[]]$u, 7); $vpp = [BitConverter]::ToUInt32([byte[]]$u, 11)
if ($reference -ne 3300 -or [Math]::Abs([int]$vdd - 1978) -gt 15 -or [Math]::Abs([int]$vpp - 4473) -gt 15) {
    throw "'U' read $reference / $vdd / $vpp mV"
}

# 'O' refused, then 'P' exactly
$rest = [byte[]]$actual[($head + 15)..($actual.Length - 1)]
$tail = [Collections.Generic.List[byte]]::new()
$tail.AddRange([byte[]](0x45, 0, 0))
$tail.AddRange([byte[]](0x41, 16, 0)); $tail.AddRange([BitConverter]::GetBytes([uint32]0))
$tail.AddRange([BitConverter]::GetBytes([uint32]4500)); $tail.AddRange([BitConverter]::GetBytes([uint32]2000))
$tail.AddRange([BitConverter]::GetBytes([uint32]0))
if ($rest.Length -ne $tail.Count -or -not [Linq.Enumerable]::SequenceEqual($rest, [byte[]]$tail.ToArray())) {
    Write-Host "expected: $(& $hex $tail)"
    Write-Host "actual:   $(& $hex $rest)"
    throw "'O' and 'P''s answers differ"
}

# the log: LEDs, the DACs' order, the probe's clock
$log = Get-Content $logFile
function At($line) { [double]($line -replace '^\[\s*([0-9.]+) ms\].*$', '$1') }
foreach ($line in "GPIO4 high", "GPIO17 high") {
    if (-not ($log | Where-Object { $_ -match "\] $line$" -and (At $_) -ge 200 })) { throw "no '$line' after 'L' 0x05" }
}
$refused = @($log | Where-Object { $_ -match "\] GPIO2[56] DAC" -and $_ -notmatch "\(step 0\)" -and (At $_) -ge 500 -and (At $_) -lt 600 })
if ($refused.Count -ne 0) { $refused | ForEach-Object { Write-Host $_ }; throw "a DAC moved for the refused 'O'" }
$dacs = @($log | Where-Object { $_ -match "\] GPIO2[56] DAC" -and (At $_) -ge 600 })
$order = $dacs.Count -eq 16
for ($i = 0; $order -and $i -lt 16; $i += 4) {
    $order = $dacs[$i] -match "GPIO25 DAC" -and $dacs[$i] -notmatch "\(step 0\)" -and $dacs[$i + 1] -match "GPIO26 DAC" -and
        $dacs[$i + 2] -match "GPIO26 DAC 0.000 V" -and $dacs[$i + 3] -match "GPIO25 DAC 0.000 V"
}
if (-not $order) {
    $dacs | ForEach-Object { Write-Host $_ }
    throw "the DACs did not go VPP up, VDD up, VDD off, VPP off for each of 'P''s 4 tries"
}
$clocks = @($log | Where-Object { $_ -match "\] GPIO18 high$" -and (At $_) -ge 600 }).Count
if ($clocks -ne 261) { throw "'P' clocked $clocks rising edges on GPIO18, not 261" }

$answered = ($log | Where-Object { $_ -match "UART0: .*FREE-PDK" } | Select-Object -First 1) -replace "[^\x20-\x7e]", "."
Write-Host "OK: $($actual.Length) bytes on UART0 as expected; LEDs 1 and 3 lit by 'L'; 'U' $reference / $vdd / $vpp mV;"
Write-Host "    'O' above the limit refused with no DAC moved; 'P': flash and 3 OTP tries, each VPP then VDD up and VDD then VPP off, 261 clocks, nothing found."
Write-Host "    first version answer: $answered (the request came at 150.000 ms; the reply's 48 bytes take 4.2 ms at 115200)"
