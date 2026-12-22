# Runs the classic ESP32 firmware in ChipSharp's simulator (chipsim esp32, from tools\setup-chipsharp.ps1) and checks
# its answers byte for byte, as easypdkprog would see them on the serial port: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      (after tools\build.ps1)
# The sense inputs are fixed voltages (chipsim's --adc): GPIO34 0.188 V and GPIO35 0.6037 V, which the firmware reads
# as VDD 1.98 V and VPP 4.47 V ((volts + 0.142) x 6): just under the probe's 2.0 V and 4.5 V, so its regulation stops
# at its first step there. What it sends to UART0 (simulated time) and what must come back:
#   150 ms  'I'            -> 'A', 45, 0, "FREE-PDK EASY PROG - HW:9.1 SW:0.7 PROTO:1.3\n"
#   200 ms  'L' 0x05       -> 'A', 0, 0             (and LED 1 on GPIO4 and LED 3 on GPIO17 high)
#   250 ms  'B'            -> 'A', 1, 0, 1          (the button on GPIO13 pressed: low from 240 ms)
#   300 ms  'L' 5 + 2 bytes, then a pause; 340 ms 'I' -> the half frame dropped, the version again
#   400 ms  'R' (no payload) -> 'E', 0, 0              (a payload too short: an error frame)
#   450 ms  'Y'            -> 'E', 0, 0
#   500 ms  'U'            -> 'A', 12, 0, 3300, about 1978, about 4473 (mV; the fixed inputs)
#   550 ms  'O' 0 V / 12 V -> 'E', 0, 0             (VPP above the board's 11 V: refused, no DAC above step 0)
#   600 ms  'P'            -> 'A', 16, 0, 0, 4500, 2000, 0  (an empty socket: nothing found)
# and in chipsim's log: 'P' tries a flash IC, then the four OTP kinds, each time the +15 V switch (GPIO27, a PWM output
# at 100 %) on first, then VPP's DAC (GPIO25) up before VDD's (GPIO26), VDD's to 0 before VPP's, then the switch off;
# it clocks 320 rising edges on GPIO18 (flash: the key, the 16-bit answer, one more: 49; OTP1_2 and OTP2_2: the key and
# 2 x 16 + 12 bits: 76 each; OTP2_1: the key and 16 + 12: 60; OTP3_1: its key of 32 + 27 bits: 59) and 29 on GPIO22
# (PA0: OTP3_1's 16 + 1 + 12 bits come on PA0's clock); no DAC moves and the switch stays off for the refused 'O'.
# Every time a supply goes on the switch comes on 10 ms before it (the +15 V's start: Esp32Board.BoostSwitch), so the
# times below leave room for it.
# Then a second run, steps 4 and 5 (chipsim's --loop: a part in a Padauk chip's calibration loop on GPIO18 (PA3) and
# GPIO21 (PA4); --wave and UART2 for the IC's serial port), with VDD's sense at 0.688 V (read as 4.98 V, just under 5 V):
#   150 ms  'C' IHRC, 5 V, 4 MHz, 7 cycles -> 'A', 8, 0, a trim value and its clock: the part's clock climbs from 3.6 to
#           4.4 MHz in steps of 100 kHz every 100 ms, so the sweep finds 4 MHz near its 41st value, within 1 kHz;
#           each of the sweep's 159 steps holds PA4 high in exactly 1 of the part's passes
#  1900 ms  'C' bandgap, 5 V -> 'A', 8, 0, the first value (a multiple of 0x10) at which PA0 (GPIO22) reads low, which
#           it does from 1920 ms; its steps hold PA4 high for 1 pass, then 16 each
#  2000 ms  'X' 5 V -> 'A', 0, 0; the IC's 'U' pulses on PA7 (GPIO23, a 4800 Hz square wave = 9600 baud) from 2020 ms
#           -> 'D' "Connected @9600 baud\n"; the IC sends "hello\n" (UART2) -> 'D' frames with it; 'D' "hi" from the PC
#           -> UART2 sends "hi"; 'Q' -> 'A', 0, 0, VDD's DAC to 0
# Then 'C' IHRC alone at a 2 MHz and an 8 MHz part clock (ChipSharp's PFS154 programs calibrate at 2 MHz, free-pdk's
# examples at 8 MHz: PA3 at 1.14 MHz, 625 ns for each gate to end in), the part's clock climbing from 84 % to 100 % in
# 9 steps of 100 ms (chipsim's --loop goes up to 8 MHz), so the sweep finds the clock asked for from about its 57th (2 MHz)
# or 80th (8 MHz) value on, within 1 kHz; each of the 159 gates exactly 1 pass.
# Last, run mode at 57600 and 115200 baud (free-pdk's examples' speed): 'X', the IC's 'U' pulses on PA7 for 1 ms (a
# square wave at half the speed), "hello\n" from the IC, 'Q': "Connected @<baud> baud\n", the text, 'Q''s answer.
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsim = Join-Path $repo ".tools\chipsim\chipsim.exe"
$image = Join-Path $repo "artifacts\esp32-devkitc\PdkSharp.Esp32.rom.bin"
$out = Join-Path $repo "artifacts\emulator"
New-Item -ItemType Directory -Force $out | Out-Null
$uart = Join-Path $out "uart0.bin"
$logFile = Join-Path $out "chipsim.log"

& $chipsim esp32 $image --ms 800 --uart0 $uart --adc 'GPIO34=0.188V' --adc 'GPIO35=0.6037V' `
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
$version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.7 PROTO:1.3`n")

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

# the log: LEDs, the DACs' and the +15 V switch's order, the probe's clocks
$log = Get-Content $logFile
function At($line) { [double]($line -replace '^\[\s*([0-9.]+) ms\].*$', '$1') }
foreach ($line in "GPIO4 high", "GPIO17 high") {
    if (-not ($log | Where-Object { $_ -match "\] $line$" -and (At $_) -ge 200 })) { throw "no '$line' after 'L' 0x05" }
}
$refused = @($log | Where-Object { ($_ -match "\] GPIO2[56] DAC" -and $_ -notmatch "\(step 0\)" -or $_ -match "\] GPIO27 PWM steady high") -and
    (At $_) -ge 500 -and (At $_) -lt 600 })
if ($refused.Count -ne 0) { $refused | ForEach-Object { Write-Host $_ }; throw "a DAC moved or the +15 V came on for the refused 'O'" }
# each of 'P''s 5 tries: the switch on (chipsim reports a PWM output held high as "steady high"), VPP up, VDD up, VDD
# off, VPP off, the switch off
$supply = @($log | Where-Object { ($_ -match "\] GPIO2[56] DAC" -or $_ -match "\] GPIO27 PWM steady") -and (At $_) -ge 600 })
$order = $supply.Count -eq 30
for ($i = 0; $order -and $i -lt 30; $i += 6) {
    $order = $supply[$i] -match "GPIO27 PWM steady high" -and
        $supply[$i + 1] -match "GPIO25 DAC" -and $supply[$i + 1] -notmatch "\(step 0\)" -and $supply[$i + 2] -match "GPIO26 DAC" -and
        $supply[$i + 2] -notmatch "\(step 0\)" -and $supply[$i + 3] -match "GPIO26 DAC 0.000 V" -and
        $supply[$i + 4] -match "GPIO25 DAC 0.000 V" -and $supply[$i + 5] -match "GPIO27 PWM steady low"
}
if (-not $order) {
    $supply | ForEach-Object { Write-Host $_ }
    throw "the supplies did not go +15 V on, VPP up, VDD up, VDD off, VPP off, +15 V off for each of 'P''s 5 tries"
}
$clocks = @($log | Where-Object { $_ -match "\] GPIO18 high$" -and (At $_) -ge 600 }).Count
if ($clocks -ne 320) { throw "'P' clocked $clocks rising edges on GPIO18, not 320" }
$pa0 = @($log | Where-Object { $_ -match "\] GPIO22 high$" -and (At $_) -ge 600 }).Count
if ($pa0 -ne 29) { throw "'P' clocked $pa0 rising edges on GPIO22 (PA0, OTP3_1's clock), not 29" }

$answered = ($log | Where-Object { $_ -match "UART0: .*FREE-PDK" } | Select-Object -First 1) -replace "[^\x20-\x7e]", "."
Write-Host "OK: $($actual.Length) bytes on UART0 as expected; LEDs 1 and 3 lit by 'L'; 'U' $reference / $vdd / $vpp mV;"
Write-Host "    'O' above the limit refused with no DAC moved and the +15 V off; 'P': flash and 4 OTP tries, each +15 V on, VPP then VDD up,"
Write-Host "    VDD then VPP off, +15 V off; 320 clocks on PA3 and 29 on PA0 (OTP3_1), nothing found."
Write-Host "    first version answer: $answered (the request came at 150.000 ms; the reply's 48 bytes take 4.2 ms at 115200)"

# ---- the second run: 'C' (calibration) and run mode ('X', 'D', 'Q') ----
$uart2 = Join-Path $out "uart0-steps45.bin"
$logFile2 = Join-Path $out "chipsim-steps45.log"
$loops = @()
$hertz = 3600000
foreach ($at in 150, 250, 350, 450, 550, 650, 750, 850, 950) {
    $loops += '--loop'; $loops += "GPIO18,GPIO21=$hertz@$($at)ms"; $hertz += 100000
}
& $chipsim esp32 $image --ms 2150 --uart0 $uart2 --adc 'GPIO34=0.688V' --adc 'GPIO35=0V' @loops `
    --send 'UART0=C\x10\x01\x00\x00\x00\x88\x13\x00\x00\x00\x09\x3d\x00\x07\x00\x00\x00@150ms' `
    --input GPIO22=high --input GPIO22=low@1920ms `
    --send 'UART0=C\x10\x03\x00\x00\x00\x88\x13\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00@1900ms' `
    --send 'UART0=X\x04\x88\x13\x00\x00@2000ms' `
    --wave GPIO23=4800@2020ms --wave GPIO23=0@2025ms `
    --send 'UART2=hello\n@2040ms' `
    --send 'UART0=D\x02hi@2060ms' `
    --send 'UART0=Q\x00@2090ms' *> $logFile2
if ($LASTEXITCODE -ne 0) { Get-Content $logFile2; throw "chipsim failed ($LASTEXITCODE)" }

# UART0's bytes as frames: [type][length, 2 bytes][payload]
$bytes = [IO.File]::ReadAllBytes($uart2)
$frames = [Collections.Generic.List[object]]::new()
for ($i = 0; $i -lt $bytes.Length;) {
    if ($i + 3 -gt $bytes.Length) { throw "a frame cut short at byte $i of $(& $hex $bytes)" }
    $length = $bytes[$i + 1] + 256 * $bytes[$i + 2]
    if ($i + 3 + $length -gt $bytes.Length) { throw "a frame cut short at byte $i of $(& $hex $bytes)" }
    $payload = if ($length -gt 0) { [byte[]]$bytes[($i + 3)..($i + 2 + $length)] } else { [byte[]]@() }
    $frames.Add([pscustomobject]@{ Type = [char]$bytes[$i]; Payload = $payload })
    $i += 3 + $length
}
$show = ($frames | ForEach-Object { "$($_.Type)[$(if ($_.Payload.Length) { & $hex $_.Payload })]" }) -join " "
function Frame($n, $type, $length) {
    if ($frames.Count -le $n -or $frames[$n].Type -ne $type -or $frames[$n].Payload.Length -ne $length) {
        throw "frame $n is not '$type' with $length bytes: $show"
    }
    $frames[$n].Payload
}

# 'C' IHRC: a value near the 41st, 4 MHz within 1 kHz
$ihrc = Frame 0 'A' 8
$trim = [BitConverter]::ToUInt32($ihrc, 0); $clock = [BitConverter]::ToUInt32($ihrc, 4)
if ($trim -lt 38 -or $trim -gt 52 -or [Math]::Abs([long]$clock - 4000000) -gt 1000) { throw "'C' IHRC answered $trim, $clock Hz" }
# 'C' bandgap: a multiple of 0x10, after PA0 went low at 1920 ms (when depends on how fast VDD settled)
$bandgap = Frame 1 'A' 8
$value = [BitConverter]::ToUInt32($bandgap, 0)
if ($value % 16 -ne 0 -or $value -lt 0x20 -or $value -gt 0xC0 -or [BitConverter]::ToUInt32($bandgap, 4) -ne 0) {
    throw "'C' bandgap answered $(& $hex $bandgap)"
}
# 'X', then the IC's speed and bytes in 'D' frames, then 'Q'
[void](Frame 2 'A' 0)
$connected = [Text.Encoding]::ASCII.GetString((Frame 3 'D' 21))
if ($connected -ne "Connected @9600 baud`n") { throw "run mode said '$connected'" }
$received = ""
$n = 4
while ($n -lt $frames.Count -and $frames[$n].Type -eq 'D') { $received += [Text.Encoding]::ASCII.GetString($frames[$n].Payload); $n++ }
if ($received -ne "hello`n") { throw "run mode forwarded '$received': $show" }
[void](Frame $n 'A' 0)
if ($frames.Count -ne $n + 1) { throw "more frames than expected: $show" }

# the log: every gate of the IHRC sweep 1 pass, the bandgap's 1 then 16 each; 'hi' on UART2; VDD's DAC off at 'Q'
$log2 = Get-Content $logFile2
$passes = @($log2 | Where-Object { $_ -match "\] loop: GPIO21 high in " } |
    ForEach-Object { [pscustomobject]@{ At = (At $_); Passes = [int]($_ -replace '^.*high in (\d+) pass.*$', '$1') } })
$sweep = @($passes | Where-Object { $_.At -lt 1900 })
if ($sweep.Count -ne 159 -or @($sweep | Where-Object { $_.Passes -ne 1 }).Count -ne 0) {
    throw "the IHRC sweep's gates: $($sweep.Count), passes $(($sweep | ForEach-Object Passes | Sort-Object -Unique) -join ', ')"
}
$steps = @($passes | Where-Object { $_.At -ge 1900 -and $_.At -lt 2000 })
if ($steps.Count -ne 1 + $value / 16 -or $steps[0].Passes -ne 1 -or @($steps | Select-Object -Skip 1 | Where-Object { $_.Passes -ne 16 }).Count -ne 0) {
    throw "the bandgap's gates: $(($steps | ForEach-Object Passes) -join ', ')"
}
if (-not ($log2 | Where-Object { $_ -match "\] UART2: hi" })) { throw "'D' hi did not reach UART2" }
if (-not ($log2 | Where-Object { $_ -match "\] GPIO26 DAC 0.000 V" -and (At $_) -ge 2090 })) { throw "'Q' did not switch VDD off" }
if (-not ($log2 | Where-Object { $_ -match "\] GPIO27 PWM steady low" -and (At $_) -ge 2090 })) { throw "'Q' did not switch the +15 V off" }

Write-Host "OK: steps 4-5: 'C' IHRC -> trim $trim at $clock Hz (159 gates of 1 pass each); 'C' bandgap -> 0x$($value.ToString('X2'))"
Write-Host "    ($($steps.Count) gates: 1 pass, then 16 each); 'X' -> 'Connected @9600 baud', 'hello' forwarded, 'hi' to UART2; 'Q' VDD off."

# ---- 'C' IHRC at a 2 MHz and an 8 MHz part clock ----
foreach ($target in 2000000, 8000000) {
    $uart3 = Join-Path $out "uart0-ihrc-$target.bin"
    $logFile3 = Join-Path $out "chipsim-ihrc-$target.log"
    $loops = @()
    $hertz = [int]($target * 0.84)
    foreach ($at in 150, 250, 350, 450, 550, 650, 750, 850, 950) {
        $loops += '--loop'; $loops += "GPIO18,GPIO21=$hertz@$($at)ms"; $hertz += [int]($target * 0.02)
    }
    $request = [Collections.Generic.List[byte]]::new()
    foreach ($word in 1, 5000, $target, 7) { $request.AddRange([BitConverter]::GetBytes([uint32]$word)) }
    $send = 'UART0=C\x10' + (($request | ForEach-Object { '\x' + $_.ToString('x2') }) -join '') + '@150ms'
    & $chipsim esp32 $image --ms 2700 --uart0 $uart3 --adc 'GPIO34=0.688V' --adc 'GPIO35=0V' @loops --send $send *> $logFile3
    if ($LASTEXITCODE -ne 0) { Get-Content $logFile3; throw "chipsim failed ($LASTEXITCODE)" }
    $answer = [IO.File]::ReadAllBytes($uart3)
    if ($answer.Length -ne 11 -or $answer[0] -ne 0x41 -or $answer[1] -ne 8 -or $answer[2] -ne 0) { throw "'C' IHRC at $target Hz answered $(& $hex $answer)" }
    $trim = [BitConverter]::ToUInt32($answer, 3); $clock = [BitConverter]::ToUInt32($answer, 7)
    if ($trim -lt 45 -or $trim -gt 95 -or [Math]::Abs([long]$clock - $target) -gt 1000) { throw "'C' IHRC at $target Hz answered $trim, $clock Hz" }
    $passes = @(Get-Content $logFile3 | Where-Object { $_ -match "\] loop: GPIO21 high in " } |
        ForEach-Object { [int]($_ -replace '^.*high in (\d+) pass.*$', '$1') })
    if ($passes.Count -ne 159 -or @($passes | Where-Object { $_ -ne 1 }).Count -ne 0) {
        throw "the IHRC sweep at $target Hz: $($passes.Count) gates, passes $(($passes | Sort-Object -Unique) -join ', ')"
    }
    Write-Host "OK: 'C' IHRC at $($target / 1000000) MHz -> trim $trim at $clock Hz (159 gates of 1 pass each)"
}

# ---- run mode at 57600 and 115200 baud ----
foreach ($baud in 57600, 115200) {
    $uart4 = Join-Path $out "uart0-run-$baud.bin"
    $logFile4 = Join-Path $out "chipsim-run-$baud.log"
    & $chipsim esp32 $image --ms 260 --uart0 $uart4 --adc 'GPIO34=0.688V' --adc 'GPIO35=0V' `
        --send 'UART0=X\x04\x88\x13\x00\x00@150ms' --wave "GPIO23=$($baud / 2)@170ms" --wave 'GPIO23=0@171ms' `
        --send 'UART2=hello\n@200ms' --send 'UART0=Q\x00@230ms' *> $logFile4
    if ($LASTEXITCODE -ne 0) { Get-Content $logFile4; throw "chipsim failed ($LASTEXITCODE)" }
    $actual = [IO.File]::ReadAllBytes($uart4)
    $connected = [Text.Encoding]::ASCII.GetBytes("Connected @$baud baud`n")
    $expected = [Collections.Generic.List[byte]]::new()
    $expected.AddRange([byte[]](0x41, 0, 0, 0x44, $connected.Length, 0)); $expected.AddRange($connected)
    $expected.AddRange([byte[]](0x44, 6, 0)); $expected.AddRange([Text.Encoding]::ASCII.GetBytes("hello`n"))
    $expected.AddRange([byte[]](0x41, 0, 0))
    if (-not [Linq.Enumerable]::SequenceEqual([byte[]]$actual, [byte[]]$expected.ToArray())) {
        throw "run mode at $baud baud: $(& $hex $actual)"
    }
    Write-Host "OK: run mode at $baud baud: 'X', 'Connected @$baud baud', 'hello' forwarded, 'Q'"
}
