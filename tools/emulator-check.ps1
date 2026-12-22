# Runs the classic ESP32 firmware in ChipSharp's simulator (chipsim esp32, from tools\setup-chipsharp.ps1) and checks
# its answers byte for byte, as easypdkprog would see them on the serial port: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check.ps1      (after tools\build.ps1)
# The sense inputs are fixed voltages (chipsim's --adc): GPIO34 0.188 V and GPIO35 0.6037 V, which the firmware reads
# as VDD 1.98 V and VPP 4.47 V ((volts + 0.142) x 6): just under the probe's 2.0 V and 4.5 V, so its regulation stops
# at its first step there. What it sends to UART0 (simulated time) and what must come back:
#   150 ms  'I'            -> 'A', 45, 0, "FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3\n"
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
# Then run mode at 57600 and 115200 baud (free-pdk's examples' speed): 'X', the IC's 'U' pulses on PA7 for 1 ms (a
# square wave at half the speed), "hello\n" from the IC, 'Q': "Connected @<baud> baud\n", the text, 'Q''s answer.
# Last, a Padauk chip in the socket (ChipSharp's chipsim --padauk: the chip on the ESP32's pins, its supplies worked out
# from the DACs through their stages and the +15 V switch, their measurements fed back to ADC1, no --adc): 'P' at 600 ms
# with each chip chipsim has, and an empty socket, answers 'A', 16 bytes: the chip's raw id (as fpdk.c's probe returns
# it), VPP 4500, VDD 2000, its type (FLASH 0xF0, OTP1_2 0x12, OTP2_1 0x21, OTP2_2 0x22; 0 for nothing), with the socket's
# lines in their order (programming mode, then the key the chip answers; an OTP2_x chip ignores the OTP1_2 try's key; an
# empty socket says so on each of the five tries). And easypdkprog's flows on a chip whose memory a file keeps: a PFS154
# erased ('E', 2 pulses of 5 ms at VDD 3 V, VPP 9 V), blank-checked ('Z', 2031 words read), 8 words written ('S', 'W': 6 of
# them, the 2 blank ones skipped, at VDD 5.8 V, VPP 8.5 V, pulses of about 16.5 us), verified ('V'), read back ('R', 'G');
# a PMS150C (OTP1_2) blank-checked (its id session first: 1014 words read), 4 words written at VDD 5.8 V, VPP 10.5 V
# (pulses of about 31 us), read back; then the same PMS150C again, whose blank check now fails. A PMS150G (OTP1_2, id 0x639,
# its words scrambled in the chip; ChipSharp's client writes it, easypdkprog 1.3 cannot): blank-checked, 4 words written
# at VDD 6.5 V and VPP 6.5 V (PdkSharp 0.8 lets this chip alone go above 6.0 V, up to 6.6 V), read back as the chip keeps
# them (what was sent: the socket moves the bits on its lines), the socket's file holding the program's words (the bits
# moved back: 0 and 11, 2 and 6, 4 and 9 swapped in words 0-31); then a fresh PMS150G: the firmware refuses a write at
# VDD 6.7 V (0xFFFD) with no write frame sent, and a write at 6.0 V goes out but the chip takes nothing below its write's
# 6.6 V (the socket says "not written"), so it reads back blank.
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
$version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3`n")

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

# ---- 'P' with each chip in the socket (chipsim's --padauk on the ESP32's pins) ----
$socketPins = 'pa3=GPIO18,pa6=GPIO19,pa4=GPIO21,vdd=GPIO26x2,vpp=GPIO25x3.941,boost=GPIO27,vdd-sense=GPIO34/6-0.142,vpp-sense=GPIO35/6-0.142'
# the chip: its raw id and type in 'P''s answer, and the socket's lines that must come, in order
$chips = [ordered]@{
    pfs154 = 0xAA1, 0xF0, @('PFS154 programming mode \(VPP ', 'PFS154 read command at VDD .*; answered 0x0aa1$')
    pfs173 = 0xEA2, 0xF0, @('PFS173 programming mode \(VPP ', 'PFS173 read command at VDD .*; answered 0x0ea2$')
    pfs172 = 0x653, 0xF0, @('PFS172 programming mode \(VPP ', 'PFS172 command 0x6 at VDD .*; answered 0x0ca6$')
    pfs122 = 0x653, 0xF0, @('PFS122 programming mode \(VPP ', 'PFS122 command 0x6 at VDD .*; answered 0x0ca6$')
    pms150c = 0x28580, 0x12, @('PMS150C programming mode \(VPP ', 'PMS150C write command at VDD ')
    pms150g = 0x18E40, 0x12, @('PMS150G programming mode \(VPP ', 'PMS150G write command at VDD ')
    pms154c = 0xE060, 0x12, @('PMS154C programming mode \(VPP ', 'PMS154C write command at VDD ')
    pms171b = 0xD360, 0x22, @('PMS171B key 0xa5a5a5a7 at VDD .*: not its own, ignored until VDD goes$', 'PMS171B programming mode \(VPP ', 'PMS171B write command at VDD ')
    pms152 = 0xA270, 0x22, @('PMS152 key 0xa5a5a5a7 at VDD .*: not its own, ignored until VDD goes$', 'PMS152 programming mode \(VPP ', 'PMS152 write command at VDD ')
    pms133 = 0x1832, 0x21, @('PMS133 key 0xa5a5a5a7 at VDD .*: not its own, ignored until VDD goes$', 'PMS133 programming mode \(VPP ', 'PMS133 write command at VDD ')
    empty = 0, 0, @('empty VDD up with VPP .*: nothing in the socket$')
}
function Socket($lines) { @($lines | Where-Object { $_ -match '\] socket ' } | ForEach-Object { $_ -replace '^.*\] socket ', '' }) }
# the patterns, each matched by a socket line after the one before matched
function InOrder($lines, $patterns) {
    $at = 0
    foreach ($pattern in $patterns) {
        while ($at -lt $lines.Count -and $lines[$at] -notmatch $pattern) { $at++ }
        if ($at -ge $lines.Count) { return $false }
        $at++
    }
    $true
}
foreach ($chip in $chips.Keys) {
    $id, $type, $patterns = $chips[$chip]
    $uart5 = Join-Path $out "uart0-socket-$chip.bin"
    $logFile5 = Join-Path $out "chipsim-socket-$chip.log"
    & $chipsim esp32 $image --ms 1000 --uart0 $uart5 --padauk "$chip,$socketPins" --send 'UART0=P\x00@600ms' *> $logFile5
    if ($LASTEXITCODE -ne 0) { Get-Content $logFile5 | Select-Object -Last 20; throw "chipsim failed ($LASTEXITCODE)" }
    $answer = [IO.File]::ReadAllBytes($uart5)
    $expected = [Collections.Generic.List[byte]]::new()
    $expected.AddRange([byte[]](0x41, 16, 0))
    foreach ($word in $id, 4500, 2000, $type) { $expected.AddRange([BitConverter]::GetBytes([uint32]$word)) }
    if (-not [Linq.Enumerable]::SequenceEqual([byte[]]$answer, [byte[]]$expected.ToArray())) { throw "'P' with a $chip answered $(& $hex $answer)" }
    $socket = Socket (Get-Content $logFile5)
    if (-not (InOrder $socket $patterns)) { $socket | ForEach-Object { Write-Host "  $_" }; throw "the socket's lines for 'P' with a $chip" }
    if ($chip -eq 'empty' -and @($socket | Where-Object { $_ -match 'nothing in the socket' }).Count -ne 5) { throw "the empty socket's tries: $($socket -join '; ')" }
}
Write-Host "OK: 'P' with each chip in the socket: $(($chips.Keys | ForEach-Object { "$_ 0x$($chips[$_][0].ToString('X'))/0x$($chips[$_][1].ToString('X2'))" }) -join ', ')"

# ---- easypdkprog's flows on a chip whose memory a file keeps (fpdkusb.c's payloads) ----
function U16($value) { [BitConverter]::GetBytes([uint16]$value) }
function U32($value) { [BitConverter]::GetBytes([uint32]$value) }
function Frame($command, [byte[]]$payload) { , [byte[]](@([byte][char]$command, [byte]$payload.Length) + $payload) }
function Escaped([byte[]]$bytes) { ($bytes | ForEach-Object { '\x' + $_.ToString('x2') }) -join '' }
# the IC's id and type, then VDD and VPP for the command, then for the operation, in millivolts
function Head($id, $type, $command, $operation) { [byte[]]((U16 $id) + @([byte]$type) + (U32 $command[0]) + (U32 $command[1]) + (U32 $operation[0]) + (U32 $operation[1])) }
function ReadFrame($id, $type, $command, $read, $address, $addressBits, $dataBits, $count) {
    Frame 'R' ((Head $id $type $command $read) + (U16 $address) + @([byte]$addressBits) + (U16 0) + @([byte]$dataBits) + (U16 $count)) }
function WriteFrame($id, $type, $command, $write, $address, $addressBits, $dataBits, $count, $block, $groups, $pulses) {
    Frame 'W' ((Head $id $type $command $write) + (U16 $address) + @([byte]$addressBits) + (U16 0) + @([byte]$dataBits) + (U16 $count) + @([byte]$block, [byte]$groups, [byte]$pulses)) }
function EraseFrame($id, $type, $command, $erase, $clocks) { Frame 'E' ((Head $id $type $command $erase) + @([byte]$clocks)) }
function BlankFrame($id, $type, $command, $read, $addressBits, $dataBits, $words, $start, $end) {
    Frame 'Z' ((Head $id $type $command $read) + @([byte]$addressBits, [byte]$dataBits) + (U16 $words) + @([byte]0) + (U16 $start) + (U16 $end)) }
function VerifyFrame($id, $type, $command, $read, $address, $addressBits, $dataBits, $count) {
    Frame 'V' ((Head $id $type $command $read) + (U16 $address) + @([byte]$addressBits) + (U16 0) + @([byte]$dataBits) + (U16 $count) + @([byte]0) + (U16 0xFFFF) + (U16 0xFFFF)) }
function SetFrame([byte[]]$data) { Frame 'S' ((U16 0) + $data) }
function GetFrame($count) { Frame 'G' ((U16 0) + (U16 $count)) }
function Words([int[]]$words) { [byte[]]($words | ForEach-Object { [BitConverter]::GetBytes([uint16]$_) } | ForEach-Object { $_ }) }
function Flow($name, $chip, $file, $milliseconds, $sends) {
    $capture = Join-Path $out "uart0-flow-$name.bin"
    $log = Join-Path $out "chipsim-flow-$name.log"
    $arguments = @()
    foreach ($send in $sends) { $arguments += @('--send', "UART0=$(Escaped $send[1])@$($send[0])ms") }
    & $chipsim esp32 $image --ms $milliseconds --uart0 $capture --padauk "$chip,$socketPins,file=$file" @arguments *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content $log | Select-Object -Last 20; throw "chipsim failed ($LASTEXITCODE)" }
    $list = [Collections.Generic.List[object]]::new()
    $bytes = [IO.File]::ReadAllBytes($capture)
    for ($i = 0; $i + 3 -le $bytes.Length;) {
        $length = $bytes[$i + 1] + 256 * $bytes[$i + 2]
        $payload = if ($length -gt 0) { & $hex $bytes[($i + 3)..($i + 2 + $length)] } else { "" }
        $list.Add([pscustomobject]@{ Type = [char]$bytes[$i]; Payload = $payload })
        $i += 3 + $length
    }
    return $list, @(Socket (Get-Content $log))
}
function Answers($answers, [string[]]$expected, $what) {
    $shown = ($answers | ForEach-Object { "$($_.Type)[$($_.Payload)]" }) -join " "
    if ($shown -ne ($expected -join " ")) { throw "$what answered $shown, not $($expected -join ' ')" }
}

# a PFS154 (FLASH_1, id 0xAA1): erase, blank check, 8 words written at 0x10, verified, read back into the buffer
$pfs154 = Join-Path $out "socket-pfs154.hex"
Remove-Item $pfs154 -ErrorAction SilentlyContinue
$data = Words @(0x0070, 0x1234, 0x2fff, 0x3ffe, 0x0001, 0x3fff, 0x3fff, 0x0abc)
$answers, $socket = Flow 'pfs154' 'pfs154' $pfs154 3000 @(
    , @(200, (EraseFrame 0xAA1 0xF1 @(2500, 5500) @(3000, 9000) 2))
    , @(500, (BlankFrame 0xAA1 0xF1 @(2500, 5500) @(2500, 5500) 13 14 2048 0x7E0 0x7F0))
    , @(1400, (SetFrame $data))
    , @(1450, (WriteFrame 0xAA1 0xF1 @(2500, 5500) @(5800, 8500) 0x10 13 14 8 4 1 8))
    , @(1900, (VerifyFrame 0xAA1 0xF1 @(2500, 5500) @(2500, 5500) 0x10 13 14 8))
    , @(2200, (ReadFrame 0xAA1 0xF1 @(2500, 5500) @(2500, 5500) 0x10 13 14 8))
    , @(2400, (GetFrame 16)))
Answers $answers @('A[A1 0A]', 'A[A1 0A]', 'A[]', 'A[A1 0A]', 'A[A1 0A]', 'A[A1 0A]', "A[$(& $hex $data)]") "the PFS154's flows"
foreach ($pattern in '^PFS154 erased: 2 pulses of 5\.0 ms at VDD 2\.9\d V, VPP 8\.9\d V$', '^PFS154 read 2031 words, 0x000 to 0x7ff, at VDD ',
    '^PFS154 wrote 2 blocks, 6 words from 0x010 to 0x017, at VDD 5\.8\d V, VPP 8\.4\d V; pulses 1[56]\.\d to 1[67]\.\d us$',
    '^PFS154 read 8 words, 0x010 to 0x017, at VDD ') {
    if (-not ($socket | Where-Object { $_ -match $pattern })) { $socket | ForEach-Object { Write-Host "  $_" }; throw "no socket line '$pattern' in the PFS154's flows" }
}
if (-not (Test-Path $pfs154)) { throw "the socket did not keep the PFS154's memory in $pfs154" }

# a PMS150C (OTP1_2, id 0xA16): blank check (its id session first), 4 words written at 0, read back; then again: not blank
$pms150c = Join-Path $out "socket-pms150c.bin"
Remove-Item $pms150c -ErrorAction SilentlyContinue
$otp = Words @(0x0070, 0x1234, 0x0aaa, 0x0555)
$answers, $socket = Flow 'pms150c' 'pms150c' $pms150c 2000 @(
    , @(200, (BlankFrame 0xA16 0x12 @(3000, 5000) @(3000, 5000) 12 13 1024 0x3F6 0x400))
    , @(700, (SetFrame $otp))
    , @(750, (WriteFrame 0xA16 0x12 @(4300, 8000) @(5800, 10500) 0 12 13 4 2 1 8))
    , @(1300, (ReadFrame 0xA16 0x12 @(3000, 5000) @(3000, 5000) 0 12 13 4))
    , @(1600, (GetFrame 8)))
Answers $answers @('A[16 0A]', 'A[]', 'A[16 0A]', 'A[16 0A]', "A[$(& $hex $otp)]") "the PMS150C's flows"
foreach ($pattern in '^PMS150C read 1014 words, 0x000 to 0x3f5, at VDD ',
    '^PMS150C wrote 2 blocks, 4 words from 0x000 to 0x003, at VDD 5\.8\d V, VPP 10\.4\d V; pulses 3[01]\.\d to 3[12]\.\d us$',
    '^PMS150C read 4 words, 0x000 to 0x003, at VDD ') {
    if (-not ($socket | Where-Object { $_ -match $pattern })) { $socket | ForEach-Object { Write-Host "  $_" }; throw "no socket line '$pattern' in the PMS150C's flows" }
}
if (-not (InOrder $socket @('^PMS150C write command at VDD 2\.9\d V, VPP 5\.0\d V$', '^PMS150C read 1014 words'))) {
    throw "the PMS150C's blank check did not start with its id session"
}
$again, $socket = Flow 'pms150c-again' 'pms150c' $pms150c 700 @(, @(200, (BlankFrame 0xA16 0x12 @(3000, 5000) @(3000, 5000) 12 13 1024 0x3F6 0x400)))
if ($again.Count -ne 1 -or ($again[0].Type -eq 'A' -and $again[0].Payload -eq '16 0A')) {
    throw "the written PMS150C's blank check answered $(($again | ForEach-Object { "$($_.Type)[$($_.Payload)]" }) -join ' ')"
}
Write-Host "OK: the socket's flows: a PFS154 erased, blank, 6 of 8 words written, verified and read back; a PMS150C blank, written,"
Write-Host "    read back, and not blank the next time ($($again[0].Type)[$($again[0].Payload)])"

# a PMS150G (OTP1_2, id 0x639): blank check, 4 words written at VDD 6.5 V, VPP 6.5 V, read back as the chip keeps them
$pms150g = Join-Path $out "socket-pms150g.bin"
Remove-Item $pms150g -ErrorAction SilentlyContinue
$programWords = @(0x0070, 0x1234, 0x0aaa, 0x0555)
$sent = Words $programWords
$answers, $socket = Flow 'pms150g' 'pms150g' $pms150g 2000 @(
    , @(200, (BlankFrame 0x639 0x12 @(2500, 5500) @(2000, 2000) 12 13 1024 0x3F5 0x400))
    , @(700, (SetFrame $sent))
    , @(750, (WriteFrame 0x639 0x12 @(3500, 6500) @(6500, 6500) 0 12 13 4 2 1 8))
    , @(1300, (ReadFrame 0x639 0x12 @(2500, 5500) @(2000, 2000) 0 12 13 4))
    , @(1600, (GetFrame 8)))
Answers $answers @('A[39 06]', 'A[]', 'A[39 06]', 'A[39 06]', "A[$(& $hex $sent)]") "the PMS150G's flows"
foreach ($pattern in '^PMS150G read 1013 words, 0x000 to 0x3f4, at VDD ',
    '^PMS150G wrote 2 blocks, 4 words from 0x000 to 0x003, at VDD 6\.[45]\d V, VPP 6\.[45]\d V',
    '^PMS150G read 4 words, 0x000 to 0x003, at VDD ') {
    if (-not ($socket | Where-Object { $_ -match $pattern })) { $socket | ForEach-Object { Write-Host "  $_" }; throw "no socket line '$pattern' in the PMS150G's flows" }
}
# the socket's file: the program's words, the chip's bits moved back (0 and 11, 2 and 6, 4 and 9 swapped in words 0-31)
function Unscrambled([int]$word) {
    $out = $word
    foreach ($pair in @(0, 11), @(2, 6), @(4, 9)) {
        $a = ($word -shr $pair[0]) -band 1; $b = ($word -shr $pair[1]) -band 1
        $out = ($out -band -bnot ((1 -shl $pair[0]) -bor (1 -shl $pair[1]))) -bor ($a -shl $pair[1]) -bor ($b -shl $pair[0])
    }
    $out
}
$kept = [IO.File]::ReadAllBytes($pms150g)
$logical = @(0..3 | ForEach-Object { [BitConverter]::ToUInt16($kept, 2 * $_) })
$expectedLogical = @($programWords | ForEach-Object { Unscrambled $_ })
if (($logical -join ',') -ne ($expectedLogical -join ',')) { throw "the PMS150G's file holds $($logical -join ', '), not the program's words $($expectedLogical -join ', ')" }

# a fresh PMS150G: VDD 6.7 V refused by the firmware (no write frame), 6.0 V sent but not taken by the chip (below 6.6 V)
$pms150gLow = Join-Path $out "socket-pms150g-low.bin"
Remove-Item $pms150gLow -ErrorAction SilentlyContinue
$answers, $socket = Flow 'pms150g-low' 'pms150g' $pms150gLow 1800 @(
    , @(200, (SetFrame $sent))
    , @(250, (WriteFrame 0x639 0x12 @(3500, 6500) @(6700, 6500) 0 12 13 4 2 1 8))
    , @(500, (WriteFrame 0x639 0x12 @(3500, 6500) @(6000, 6500) 0 12 13 4 2 1 8))
    , @(1100, (ReadFrame 0x639 0x12 @(2500, 5500) @(2000, 2000) 0 12 13 4))
    , @(1400, (GetFrame 8)))
Answers $answers @('A[]', 'A[FD FF]', 'A[39 06]', 'A[39 06]', 'A[FF 1F FF 1F FF 1F FF 1F]') "the PMS150G at 6.7 V and 6.0 V"
if (-not ($socket | Where-Object { $_ -match '^PMS150G write of 0x000 to 0x001 at VDD [56]\.\d\d V, VPP 6\.[45]\d V, not its 6\.60 V and 6\.50 V: not written$' })) {
    $socket | ForEach-Object { Write-Host "  $_" }; throw "the socket did not refuse the PMS150G's write at 6.0 V"
}
if (@($socket | Where-Object { $_ -match '^PMS150G wrote ' }).Count -ne 0) { throw "the PMS150G took a write below its 6.6 V" }
Write-Host "OK: a PMS150G blank, 4 words written at VDD 6.5 V, read back as the chip keeps them, its file the program's words;"
Write-Host "    refused at 6.7 V by the firmware, not taken at 6.0 V by the chip"
