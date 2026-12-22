# Runs the RP2040 Pico or RP2350-Zero firmware in ChipSharp's RP2 simulators (rp2040js, rp2350js: ChipSharp's
# tools\rp2040-sim and tools\rp2350-sim, run with Node.js) and checks its answers byte for byte, as easypdkprog would
# see them on the USB port or the adapter's UART: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check-rp2.ps1 -Board pico [-Link usb|uart] [-Sense adc|ads1115]
#       [-ChipSharp <the ChipSharp checkout>]
# after tools\build.ps1 with the same options (its image in artifacts\<target>\, artifacts\<target>-ads1115\ for the
# ADS1115 build). Needs Node.js 18 and the simulators' packages (once: npm ci in the checkout's tools\rp2040-sim and
# tools\rp2350-sim). The checkout is -ChipSharp, else the ChipSharpRoot environment variable, else ..\ChipSharp.
#
# First run, from 300 ms (the USB port is open by then): the link's frames as tools\emulator-check.ps1 checks them on
# the ESP32 ('I' with HW:9.2 or 9.3, 'L' 0x05, 'B' with the button low, a half frame dropped, 'R' too short, 'Y'), 'U',
# 'O' 0 V / 12 V refused with no PWM moved and the +15 V switch (GPIO7) left off, and 'P' with an empty socket: 5 tries
# (a flash IC, OTP1_2, OTP2_2, OTP2_1, OTP3_1), each the +15 V switch on first (GPIO7, a PWM output held at 100 %:
# "steady high"), then VPP's PWM (GPIO2) up before VDD's (GPIO3), VDD's off before VPP's, then the switch off; 320
# rising edges on PA3 (GPIO10: 49 + 76 + 76 + 60 + 59) and 29 on PA0 (GPIO8: OTP3_1's id comes on PA0's clock),
# "nothing found". The sense inputs are fixed: GPIO26 0.3318 V and GPIO27 0.7485 V, read as VDD 1.99 V and VPP 4.49 V
# (x 6), within the ADC's 15 mV of the probe's 2.0 V and 4.5 V, so the regulation stops at its first step.
# Second run (the chip's ADC only), as the ESP32's: 'C' IHRC at 4 MHz against the simulators' --loop part on PA3
# (GPIO10) and PA4 (GPIO12), its clock climbing from 3.6 to 4.4 MHz, every gate 1 pass; 'C' bandgap with PA0 (GPIO8)
# low from 2072 ms (2074 ms on the UART link, whose 21 bytes take 1.8 ms at 115200: the first value is read later); 'X'
# with the IC's 'U' pulses on PA7 (GPIO9: a 4800 Hz square wave, 9600 baud) found by Uart.DetectBaud, "hello\n" from
# the IC (UART1), 'D' "hi\n" to it; 'Q': VDD's PWM and the +15 V switch off. Every time a supply goes on the switch
# comes on 10 ms before it (Rp2Board.BoostSwitch), so the stimuli after a supply comes on leave room for it.
# Then, as the ESP32's check: 'C' IHRC alone at a 2 MHz and an 8 MHz part clock (159 gates of exactly 1 pass each), and
# run mode at 57600 and 115200 baud ('X', the IC's 'U', "hello\n" forwarded, 'Q').
# With -Sense ads1115 the first run has ChipSharp's simulated ADS1115 on I2C0 (--i2c 0:0x48=ads1115), its A0 at 0.3332 V
# and A1 at 0.74987 V: 'U' reads exactly 3300 / 1999 / 4498 mV (one conversion, the raw reading scaled), and the rest of
# the run is the ADC's. Then the same build with no ADS1115 on the bus: its one transfer at start-up (I2C0, address
# 0x48) unanswered, the link's frames, 'U' reading VDD and VPP as 0, and an 'O' of 2.0 V / 4.5 V refused: the +15 V on,
# VDD's PWM up, its first measurement (0 V) under half the model's, VDD's PWM off and the +15 V off, VPP's PWM never
# moved. The ADS1115 build stops there (the second run's stimulus times are the ADC's).
# With either sense, 'P' at 300 ms with each chip of ChipSharp's simulated socket in turn (--padauk: the chip on the
# board's pins, its supplies worked out from the PWM through the RC filters and the +15 V switch, their measurements fed
# back to the ADC or the ADS1115), and an empty socket: 'A', 16 bytes, the chip's raw id (as fpdk.c's probe returns it),
# VPP 4500, VDD 2000, its type (FLASH 0xF0, OTP1_2 0x12, OTP2_1 0x21, OTP2_2 0x22; 0 for nothing), and the socket's
# lines in their order, as tools\emulator-check.ps1 checks them on the ESP32.
param(
    [ValidateSet("pico", "rp2350-zero")][string]$Board = "pico",
    [ValidateSet("usb", "uart")][string]$Link = "usb",
    [ValidateSet("adc", "ads1115")][string]$Sense = "adc",
    [string]$ChipSharp
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
if (-not $ChipSharp) { $ChipSharp = if ($env:ChipSharpRoot) { $env:ChipSharpRoot } else { Join-Path (Split-Path $repo -Parent) "ChipSharp" } }
$target = if ($Link -eq "usb") { "$Board-usb" } else { $Board }
$project = if ($Board -eq "pico") { "PdkSharp.Pico" } else { "PdkSharp.Rp2350Zero" }
$folder = if ($Sense -eq "ads1115") { "$target-ads1115" } else { $target }
$image = Join-Path $repo "artifacts\$folder\$project.uf2"
$simulator = Join-Path $ChipSharp $(if ($Board -eq "pico") { "tools\rp2040-sim\run.mjs" } else { "tools\rp2350-sim\run.mjs" })
$minor = if ($Board -eq "pico") { 2 } else { 3 }
$led1 = if ($Board -eq "pico") { 25 } else { 13 }
$out = Join-Path $repo "artifacts\emulator-$target-$Sense"
New-Item -ItemType Directory -Force $out | Out-Null
if (-not (Test-Path $image)) { throw "No $image`: run tools\build.ps1 -Board $Board -Link $Link -Sense $Sense first." }
if (-not (Test-Path $simulator)) { throw "No $simulator`: give -ChipSharp <the ChipSharp checkout>." }

# the PC's side: the USB console (--usb-send, --usb-file) or UART0 (--send 0=..., --uart0)
function Sent($text) { if ($Link -eq "usb") { @('--usb-send', $text) } else { @('--send', "0=$text") } }
function Run($file, $log, [int]$milliseconds, [string[]]$arguments) {
    $capture = if ($Link -eq "usb") { @('--usb-file', $file) } else { @('--uart0', $file) }
    & node $simulator $image --ms $milliseconds @capture @arguments *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content $log | Select-Object -Last 40; throw "the simulator failed ($LASTEXITCODE)" }
    if (-not (Test-Path $file)) { [IO.File]::WriteAllBytes($file, [byte[]]@()) }
}
$hex = { param($b) ($b | ForEach-Object { $_.ToString("X2") }) -join " " }
function At($line) { [double]($line -replace '^\[\s*([0-9.]+) ms\].*$', '$1') }
function Frames($bytes) {
    $list = [Collections.Generic.List[object]]::new()
    for ($i = 0; $i -lt $bytes.Length;) {
        if ($i + 3 -gt $bytes.Length) { throw "a frame cut short at byte $i of $(& $hex $bytes)" }
        $length = $bytes[$i + 1] + 256 * $bytes[$i + 2]
        if ($i + 3 + $length -gt $bytes.Length) { throw "a frame cut short at byte $i of $(& $hex $bytes)" }
        $payload = if ($length -gt 0) { [byte[]]$bytes[($i + 3)..($i + 2 + $length)] } else { [byte[]]@() }
        $list.Add([pscustomobject]@{ Type = [char]$bytes[$i]; Payload = $payload })
        $i += 3 + $length
    }
    , $list
}
function Show($frames) { ($frames | ForEach-Object { "$($_.Type)[$(if ($_.Payload.Length) { & $hex $_.Payload })]" }) -join " " }
function Frame($frames, $n, $type, $length) {
    if ($frames.Count -le $n -or $frames[$n].Type -ne $type -or $frames[$n].Payload.Length -ne $length) {
        throw "frame $n is not '$type' with $length bytes: $(Show $frames)"
    }
    , $frames[$n].Payload
}
function U32($payload, $at) { [BitConverter]::ToUInt32($payload, $at) }
# the supplies' PWM outputs (GPIO2 VPP, GPIO3 VDD) and the +15 V switch (GPIO7) from a time on, as "<gpio> on|off"
# events: a PWM output measured running, or held high ("steady high"), is on; "steady low" is off
function Supply($lines, $from) {
    @($lines | Where-Object { $_ -match "\] GPIO[237] PWM " -and (At $_) -ge $from } | ForEach-Object {
        $pin = $_ -replace '^.*\] GPIO(\d) PWM.*$', '$1'
        [pscustomobject]@{ At = (At $_); Event = "$pin $(if ($_ -match 'steady low') { 'off' } else { 'on' })" } })
}

# ---- the first run: the link, 'U', 'O', 'P' ----
$file = Join-Path $out "link.bin"
$log = Join-Path $out "link.log"
$senses = if ($Sense -eq "adc") { @('--adc', '26=0.3318V', '--adc', '27=0.7485V') }
else { @('--i2c', '0:0x48=ads1115', '--adc', '0x48:A0=0.3332V', '--adc', '0x48:A1=0.74987V') }
$linkArguments = @('--input', '6=low@350ms') +
    (Sent 'I\x00@300ms') + (Sent 'L\x01\x05@330ms') + (Sent 'B\x00@360ms') + (Sent 'L\x05\xaa\xbb@400ms') +
    (Sent 'I\x00@440ms') + (Sent 'R\x00@500ms') + (Sent 'Y\x00@550ms') + (Sent 'U\x00@600ms')
$arguments = $senses + $linkArguments + (Sent 'O\x08\x00\x00\x00\x00\xe0\x2e\x00\x00@650ms') + (Sent 'P\x00@700ms')
Run $file $log 1200 $arguments
$frames = Frames ([IO.File]::ReadAllBytes($file))
$version = "FREE-PDK EASY PROG - HW:9.$minor SW:0.8 PROTO:1.3`n"
foreach ($n in 0, 3) {
    $text = [Text.Encoding]::ASCII.GetString((Frame $frames $n 'A' $version.Length))
    if ($text -ne $version) { throw "frame $n is '$text', not the version" }
}
[void](Frame $frames 1 'A' 0)
if ((Frame $frames 2 'A' 1)[0] -ne 1) { throw "'B' did not see the button pressed: $(Show $frames)" }
[void](Frame $frames 4 'E' 0)
[void](Frame $frames 5 'E' 0)
$u = Frame $frames 6 'A' 12
$reference = U32 $u 0; $vdd = U32 $u 4; $vpp = U32 $u 8
# the ADC within its 15 mV; the ADS1115's one conversion exactly
$expected, $within = if ($Sense -eq "adc") { @(1991, 4491), 15 } else { @(1999, 4498), 0 }
if ($reference -ne 3300 -or [Math]::Abs([int]$vdd - $expected[0]) -gt $within -or [Math]::Abs([int]$vpp - $expected[1]) -gt $within) {
    throw "'U' read $reference / $vdd / $vpp mV"
}
$lines = Get-Content $log
foreach ($line in "GPIO$led1 high", "GPIO15 high") {
    if (-not ($lines | Where-Object { $_ -match "\] $line$" -and (At $_) -ge 330 })) { throw "no '$line' after 'L' 0x05" }
}

[void](Frame $frames 7 'E' 0)
$p = Frame $frames 8 'A' 16
if ((U32 $p 0) -ne 0 -or (U32 $p 4) -ne 4500 -or (U32 $p 8) -ne 2000 -or (U32 $p 12) -ne 0) { throw "'P' answered $(& $hex $p)" }
if ($frames.Count -ne 9) { throw "more frames than expected: $(Show $frames)" }
# none on for the refused 'O'; during 'P', for each of the 5 tries: the switch on, VPP up, VDD up, VDD off, VPP off,
# the switch off
$pwm = Supply $lines 650
$refused = @($pwm | Where-Object { $_.At -lt 700 -and $_.Event -match 'on' })
if ($refused.Count -ne 0) { throw "a PWM moved or the +15 V came on for the refused 'O': $(($refused | ForEach-Object Event) -join ', ')" }
$events = [Collections.Generic.List[string]]::new()
foreach ($e in $pwm | Where-Object { $_.At -ge 700 }) { if ($events.Count -eq 0 -or $events[$events.Count - 1] -ne $e.Event) { $events.Add($e.Event) } }
$order = ($events -join ", ")
if ($order -ne ((1..5 | ForEach-Object { "7 on, 2 on, 3 on, 3 off, 2 off, 7 off" }) -join ", ")) { throw "the PWMs during 'P': $order" }
$clocks = @($lines | Where-Object { $_ -match "\] GPIO10 high$" -and (At $_) -ge 700 }).Count
if ($clocks -ne 320) { throw "'P' clocked $clocks rising edges on GPIO10, not 320" }
$pa0 = @($lines | Where-Object { $_ -match "\] GPIO8 high$" -and (At $_) -ge 700 }).Count
if ($pa0 -ne 29) { throw "'P' clocked $pa0 rising edges on GPIO8 (PA0, OTP3_1's clock), not 29" }

Write-Host "OK: $target ($(if ($Sense -eq 'adc') { 'ADC' } else { 'ADS1115' })): the link's frames, 'L' LEDs, 'B' button; 'U' $reference / $vdd / $vpp mV; 'O' above"
Write-Host "    the limit refused with no PWM moved and the +15 V off; 'P': 5 tries, each +15 V on, VPP then VDD up, VDD then VPP"
Write-Host "    off, +15 V off; 320 clocks on PA3 and 29 on PA0 (OTP3_1), nothing found."

# ---- 'P' with each chip in the socket (ChipSharp's --padauk on the board's pins, the measurements fed back) ----
$socketPins = 'pa3=10,pa6=11,pa4=12,vdd=3x1.918,vpp=2x3.779,boost=7,' +
    $(if ($Sense -eq "adc") { 'vdd-sense=26/6,vpp-sense=27/6' } else { 'vdd-sense=0x48:A0/6,vpp-sense=0x48:A1/6' })
$socketBus = if ($Sense -eq "adc") { @() } else { @('--i2c', '0:0x48=ads1115') }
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
    $fileP = Join-Path $out "socket-$chip.bin"
    $logP = Join-Path $out "socket-$chip.log"
    # 'P' takes about 0.3 s with the ADC; the ADS1115's conversions make each try longer (on the RP2350-Zero up to
    # 0.22 s a try: a PMS133, found on the fourth, answers at about 1.08 s)
    Run $fileP $logP $(if ($Sense -eq "adc") { 1000 } else { 1600 }) ($socketBus + @('--padauk', "$chip,$socketPins") + (Sent 'P\x00@300ms'))
    $answer = [IO.File]::ReadAllBytes($fileP)
    $expectedP = [Collections.Generic.List[byte]]::new()
    $expectedP.AddRange([byte[]](0x41, 16, 0))
    foreach ($word in $id, 4500, 2000, $type) { $expectedP.AddRange([BitConverter]::GetBytes([uint32]$word)) }
    if (-not [Linq.Enumerable]::SequenceEqual([byte[]]$answer, [byte[]]$expectedP.ToArray())) { throw "'P' with a $chip answered $(& $hex $answer)" }
    $socket = Socket (Get-Content $logP)
    if (-not (InOrder $socket $patterns)) { $socket | ForEach-Object { Write-Host "  $_" }; throw "the socket's lines for 'P' with a $chip" }
    if ($chip -eq 'empty' -and @($socket | Where-Object { $_ -match 'nothing in the socket' }).Count -ne 5) { throw "the empty socket's tries: $($socket -join '; ')" }
}
Write-Host "OK: $target ($Sense): 'P' with each chip in the socket: $(($chips.Keys | ForEach-Object { "$_ 0x$($chips[$_][0].ToString('X'))/0x$($chips[$_][1].ToString('X2'))" }) -join ', ')"

if ($Sense -eq "ads1115") {
    # the same build with no ADS1115 on the bus
    $file = Join-Path $out "link-missing.bin"
    $log = Join-Path $out "link-missing.log"
    Run $file $log 750 ($linkArguments + (Sent 'O\x08\xd0\x07\x00\x00\x94\x11\x00\x00@650ms'))
    $frames = Frames ([IO.File]::ReadAllBytes($file))
    foreach ($n in 0, 3) {
        $text = [Text.Encoding]::ASCII.GetString((Frame $frames $n 'A' $version.Length))
        if ($text -ne $version) { throw "frame $n is '$text', not the version" }
    }
    [void](Frame $frames 1 'A' 0)
    if ((Frame $frames 2 'A' 1)[0] -ne 1) { throw "'B' did not see the button pressed: $(Show $frames)" }
    [void](Frame $frames 4 'E' 0)
    [void](Frame $frames 5 'E' 0)
    $u = Frame $frames 6 'A' 12
    if ((U32 $u 0) -ne 3300 -or (U32 $u 4) -ne 0 -or (U32 $u 8) -ne 0) { throw "'U' with no ADS1115 read $(U32 $u 0) / $(U32 $u 4) / $(U32 $u 8) mV" }
    $lines = Get-Content $log
    [void](Frame $frames 7 'E' 0)
    if ($frames.Count -ne 8) { throw "more frames than expected: $(Show $frames)" }
    # Ads1115.Open at start-up: one transfer to 0x48, unanswered; the driver then reads int.MinValue without the bus
    if (-not ($lines | Where-Object { $_ -match "\] I2C0 0x48 write: no answer" -and (At $_) -lt 300 })) {
        throw "the start-up did not look for the ADS1115 at 0x48"
    }
    $order = (@(Supply $lines 650 | ForEach-Object Event | Select-Object -Unique) -join ", ")
    if ($order -ne "7 on, 3 on, 3 off, 7 off") { throw "the supplies for 'O' with no ADS1115: $order" }
    Write-Host "OK: $target (ADS1115, none on the bus): the start-up's transfer to 0x48 unanswered; the link's frames,"
    Write-Host "    'L' LEDs, 'B' button; 'U' 3300 / 0 / 0 mV; 'O' 2.0 / 4.5 V refused: +15 V on, VDD up, VDD off, +15 V off."
    exit 0
}

# ---- the second run: 'C' and run mode ----
$file2 = Join-Path $out "steps45.bin"
$log2 = Join-Path $out "steps45.log"
$arguments = @('--adc', '26=0.8320V', '--adc', '27=0V')
$hertz = 3600000
foreach ($at in 300, 400, 500, 600, 700, 800, 900, 1000, 1100) { $arguments += @('--loop', "10,12=$hertz@$($at)ms"); $hertz += 100000 }
$arguments += (Sent 'C\x10\x01\x00\x00\x00\x88\x13\x00\x00\x00\x09\x3d\x00\x07\x00\x00\x00@300ms') +
    @('--input', '8=high', '--input', "8=low@$(if ($Link -eq 'usb') { 2072 } else { 2074 })ms") +
    (Sent 'C\x10\x03\x00\x00\x00\x88\x13\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00@2050ms') +
    (Sent 'X\x04\x88\x13\x00\x00@2150ms') + @('--wave', '9=4800@2175ms', '--wave', '9=0@2180ms', '--send', '1=hello\n@2190ms') +
    (Sent 'D\x03hi\n@2210ms') + (Sent 'Q\x00@2240ms')
Run $file2 $log2 2320 $arguments
$frames = Frames ([IO.File]::ReadAllBytes($file2))
$ihrc = Frame $frames 0 'A' 8
$trim = U32 $ihrc 0; $clock = U32 $ihrc 4
if ($trim -lt 38 -or $trim -gt 52 -or [Math]::Abs([long]$clock - 4000000) -gt 1000) { throw "'C' IHRC answered $trim, $clock Hz" }
$bandgap = Frame $frames 1 'A' 8
$value = U32 $bandgap 0
if ($value % 16 -ne 0 -or $value -lt 0x20 -or $value -gt 0xC0 -or (U32 $bandgap 4) -ne 0) { throw "'C' bandgap answered $(& $hex $bandgap)" }
[void](Frame $frames 2 'A' 0)
$connected = [Text.Encoding]::ASCII.GetString((Frame $frames 3 'D' 21))
if ($connected -ne "Connected @9600 baud`n") { throw "run mode said '$connected'" }
$received = ""
$n = 4
while ($n -lt $frames.Count -and $frames[$n].Type -eq 'D') { $received += [Text.Encoding]::ASCII.GetString($frames[$n].Payload); $n++ }
if ($received -ne "hello`n") { throw "run mode forwarded '$received': $(Show $frames)" }
[void](Frame $frames $n 'A' 0)
if ($frames.Count -ne $n + 1) { throw "more frames than expected: $(Show $frames)" }
$lines = Get-Content $log2
$passes = @($lines | Where-Object { $_ -match "\] loop: GPIO12 high in " } |
    ForEach-Object { [pscustomobject]@{ At = (At $_); Passes = [int]($_ -replace '^.*high in (\d+) pass.*$', '$1') } })
$sweep = @($passes | Where-Object { $_.At -lt 2050 })
if ($sweep.Count -ne 159 -or @($sweep | Where-Object { $_.Passes -ne 1 }).Count -ne 0) {
    throw "the IHRC sweep's gates: $($sweep.Count), passes $(($sweep | ForEach-Object Passes | Sort-Object -Unique) -join ', ')"
}
$steps = @($passes | Where-Object { $_.At -ge 2050 -and $_.At -lt 2150 })
if ($steps.Count -ne 1 + $value / 16 -or $steps[0].Passes -ne 1 -or @($steps | Select-Object -Skip 1 | Where-Object { $_.Passes -ne 16 }).Count -ne 0) {
    throw "the bandgap's gates: $(($steps | ForEach-Object Passes) -join ', ')"
}
if (-not ($lines | Where-Object { $_ -match "\] UART1: hi$" })) { throw "'D' hi did not reach UART1" }
# 'X' switched the +15 V on before VDD; 'Q' VDD off, then the switch
$run = @(Supply $lines 2150 | Where-Object { $_.Event -match '^[37] ' })
$runOrder = (@($run | ForEach-Object Event | Select-Object -Unique) -join ", ")
if ($runOrder -ne "7 on, 3 on, 3 off, 7 off") { throw "the supplies in run mode: $runOrder" }
if (-not ($run | Where-Object { $_.Event -eq "3 off" -and $_.At -ge 2240 })) { throw "'Q' did not switch VDD off" }
if (-not ($run | Where-Object { $_.Event -eq "7 off" -and $_.At -ge 2240 })) { throw "'Q' did not switch the +15 V off" }

Write-Host "OK: $target (ADC): 'C' IHRC -> trim $trim at $clock Hz (159 gates of 1 pass each); 'C' bandgap -> 0x$($value.ToString('X2')) ($($steps.Count) gates);"
Write-Host "    'X' -> 'Connected @9600 baud', 'hello' forwarded, 'hi' to UART1; 'Q' VDD off, then the +15 V."

# ---- 'C' IHRC at a 2 MHz and an 8 MHz part clock (ChipSharp's PFS154 programs calibrate at 2 MHz, its -8mhz targets
# and free-pdk's examples at 8 MHz: PA3 at 1.14 MHz, 625 ns for each gate to end in), the part's clock climbing from
# 84 % to 100 % in 9 steps of 100 ms, as the ESP32's check; each of the 159 gates exactly 1 pass ----
foreach ($clockAsked in 2000000, 8000000) {
    $file3 = Join-Path $out "ihrc-$clockAsked.bin"
    $log3 = Join-Path $out "ihrc-$clockAsked.log"
    $arguments = @('--adc', '26=0.8320V', '--adc', '27=0V')
    $hertz = [int]($clockAsked * 0.84)
    foreach ($at in 300, 400, 500, 600, 700, 800, 900, 1000, 1100) { $arguments += @('--loop', "10,12=$hertz@$($at)ms"); $hertz += [int]($clockAsked * 0.02) }
    $request = [Collections.Generic.List[byte]]::new()
    foreach ($word in 1, 5000, $clockAsked, 7) { $request.AddRange([BitConverter]::GetBytes([uint32]$word)) }
    $arguments += (Sent ('C\x10' + (($request | ForEach-Object { '\x' + $_.ToString('x2') }) -join '') + '@300ms'))
    Run $file3 $log3 2900 $arguments
    $frames = Frames ([IO.File]::ReadAllBytes($file3))
    $answer = Frame $frames 0 'A' 8
    if ($frames.Count -ne 1) { throw "more frames than expected: $(Show $frames)" }
    $trim = U32 $answer 0; $clock = U32 $answer 4
    if ($trim -lt 45 -or $trim -gt 95 -or [Math]::Abs([long]$clock - $clockAsked) -gt 1000) { throw "'C' IHRC at $clockAsked Hz answered $trim, $clock Hz" }
    $passes = @(Get-Content $log3 | Where-Object { $_ -match "\] loop: GPIO12 high in " } | ForEach-Object { [int]($_ -replace '^.*high in (\d+) pass.*$', '$1') })
    if ($passes.Count -ne 159 -or @($passes | Where-Object { $_ -ne 1 }).Count -ne 0) {
        throw "the IHRC sweep at $clockAsked Hz: $($passes.Count) gates, passes $(($passes | Sort-Object -Unique) -join ', ')"
    }
    Write-Host "OK: 'C' IHRC at $($clockAsked / 1000000) MHz -> trim $trim at $clock Hz (159 gates of 1 pass each)"
}

# ---- run mode at 57600 and 115200 baud (ChipSharp's Padauk console at 2 and 8 MHz): 'X', the IC's 'U' pulses on PA7
# for 1 ms (a square wave at half the speed), "hello\n" from the IC, 'Q'; the IC's bytes may come in several 'D' frames ----
foreach ($baud in 57600, 115200) {
    $file4 = Join-Path $out "run-$baud.bin"
    $log4 = Join-Path $out "run-$baud.log"
    Run $file4 $log4 400 (@('--adc', '26=0.8320V', '--adc', '27=0V') + (Sent 'X\x04\x88\x13\x00\x00@300ms') +
        @('--wave', "9=$($baud / 2)@325ms", '--wave', '9=0@326ms', '--send', '1=hello\n@350ms') + (Sent 'Q\x00@380ms'))
    $frames = Frames ([IO.File]::ReadAllBytes($file4))
    [void](Frame $frames 0 'A' 0)
    $connected = "Connected @$baud baud`n"
    if ([Text.Encoding]::ASCII.GetString((Frame $frames 1 'D' $connected.Length)) -ne $connected) { throw "run mode at $baud baud: $(Show $frames)" }
    $received = ""
    $n = 2
    while ($n -lt $frames.Count -and $frames[$n].Type -eq 'D') { $received += [Text.Encoding]::ASCII.GetString($frames[$n].Payload); $n++ }
    if ($received -ne "hello`n") { throw "run mode at $baud baud forwarded '$received': $(Show $frames)" }
    [void](Frame $frames $n 'A' 0)
    if ($frames.Count -ne $n + 1) { throw "more frames than expected: $(Show $frames)" }
    Write-Host "OK: run mode at $baud baud: 'X', 'Connected @$baud baud', 'hello' forwarded, 'Q'"
}
