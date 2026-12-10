# Runs the RP2040 Pico or RP2350-Zero firmware in ChipSharp's RP2 simulators (rp2040js, rp2350js: ChipSharp's
# tools\rp2040-sim and tools\rp2350-sim, run with Node.js from the ChipSharp checkout) and checks its answers byte for
# byte, as easypdkprog would see them on the USB port or the adapter's UART: no board, no serial port, no flashing.
#   powershell -ExecutionPolicy Bypass -File tools\emulator-check-rp2.ps1 -Board pico [-Link usb|uart] [-Sense adc|ads1115]
# after tools\build.ps1 with the same options (its image in artifacts\<target>\). Needs Node.js 18 and the simulators'
# packages (once: npm ci in ..\ChipSharp\tools\rp2040-sim and ..\ChipSharp\tools\rp2350-sim).
#
# First run, from 300 ms (the USB port is open by then): the link's frames as tools\emulator-check.ps1 checks them on
# the ESP32 ('I', 'L' 0x05, 'B' with the button low, a half frame dropped, 'R' too short, 'Y'), 'U', 'O' 0 V / 12 V
# refused with no PWM moved, and 'P' with an empty socket: VPP's PWM (GPIO2) up before VDD's (GPIO3) and VDD's off
# before VPP's, for the flash IC and the three OTP kinds, 261 rising edges on PA3 (GPIO10), "nothing found". The sense
# inputs are fixed: GPIO26 0.3318 V and GPIO27 0.7485 V, read as VDD 1.99 V and VPP 4.49 V (x 6), within the ADC's
# 15 mV of the probe's 2.0 V and 4.5 V, so the regulation stops at its first step.
# Second run (the chip's ADC only), as the ESP32's: 'C' IHRC at 4 MHz against the simulators' --loop part on PA3
# (GPIO10) and PA4 (GPIO12), its clock climbing from 3.6 to 4.4 MHz, every gate 1 pass; 'C' bandgap with PA0 (GPIO8)
# low from 2062 ms; 'X' with the IC's 'U' pulses on PA7 (GPIO9), "hello\n" from the IC (UART1), 'D' "hi\n" to it; 'Q'.
# With -Sense ads1115 there is no ADS1115 in the simulators: the first run stops after 'U', which reads VDD and VPP as 0
# with the ADS1115's transfers on I2C0 (address 0x48) unanswered.
param(
    [ValidateSet("pico", "rp2350-zero")][string]$Board = "pico",
    [ValidateSet("usb", "uart")][string]$Link = "usb",
    [ValidateSet("adc", "ads1115")][string]$Sense = "adc",
    [string]$ChipSharp
)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
if (-not $ChipSharp) { $ChipSharp = Join-Path (Split-Path $repo -Parent) "ChipSharp" }
$target = if ($Link -eq "usb") { "$Board-usb" } else { $Board }
$project = if ($Board -eq "pico") { "PadaukProgrammer.Pico" } else { "PadaukProgrammer.Rp2350Zero" }
$image = Join-Path $repo "artifacts\$target\$project.uf2"
$simulator = Join-Path $ChipSharp $(if ($Board -eq "pico") { "tools\rp2040-sim\run.mjs" } else { "tools\rp2350-sim\run.mjs" })
$minor = if ($Board -eq "pico") { 2 } else { 3 }
$led1 = if ($Board -eq "pico") { 25 } else { 13 }
$out = Join-Path $repo "artifacts\emulator-$target-$Sense"
New-Item -ItemType Directory -Force $out | Out-Null
if (-not (Test-Path $image)) { throw "No $image`: run tools\build.ps1 -Board $Board -Link $Link -Sense $Sense first." }

# the PC's side: the USB console (--usb-send, --usb-file) or UART0 (--send 0=..., --uart0)
function Sent($text) { if ($Link -eq "usb") { @('--usb-send', $text) } else { @('--send', "0=$text") } }
function Run($file, $log, [int]$milliseconds, [string[]]$arguments) {
    $capture = if ($Link -eq "usb") { @('--usb-file', $file) } else { @('--uart0', $file) }
    & node $simulator $image --ms $milliseconds @capture @arguments *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content $log; throw "the simulator failed ($LASTEXITCODE)" }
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

# ---- the first run: the link, 'U', 'O', 'P' ----
$file = Join-Path $out "link.bin"
$log = Join-Path $out "link.log"
$arguments = @('--adc', '26=0.3318V', '--adc', '27=0.7485V', '--input', '6=low@350ms') +
    (Sent 'I\x00@300ms') + (Sent 'L\x01\x05@330ms') + (Sent 'B\x00@360ms') + (Sent 'L\x05\xaa\xbb@400ms') +
    (Sent 'I\x00@440ms') + (Sent 'R\x00@500ms') + (Sent 'Y\x00@550ms') + (Sent 'U\x00@600ms')
if ($Sense -eq "adc") { $arguments += (Sent 'O\x08\x00\x00\x00\x00\xe0\x2e\x00\x00@650ms') + (Sent 'P\x00@700ms') }
Run $file $log $(if ($Sense -eq "adc") { 1100 } else { 700 }) $arguments
$frames = Frames ([IO.File]::ReadAllBytes($file))
$version = "FREE-PDK EASY PROG - HW:9.$minor SW:0.7 PROTO:1.3`n"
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
$expected = if ($Sense -eq "adc") { 1991, 4491 } else { 0, 0 }
if ($reference -ne 3300 -or [Math]::Abs([int]$vdd - $expected[0]) -gt 15 -or [Math]::Abs([int]$vpp - $expected[1]) -gt 15) {
    throw "'U' read $reference / $vdd / $vpp mV"
}
$lines = Get-Content $log
foreach ($line in "GPIO$led1 high", "GPIO15 high") {
    if (-not ($lines | Where-Object { $_ -match "\] $line$" -and (At $_) -ge 330 })) { throw "no '$line' after 'L' 0x05" }
}

if ($Sense -eq "ads1115") {
    if ($frames.Count -ne 7) { throw "more frames than expected: $(Show $frames)" }
    $i2c = @($lines | Where-Object { $_ -match "\] I2C0 0x48 " -and (At $_) -ge 600 })
    if ($i2c.Count -eq 0) { throw "'U' did not talk to the ADS1115 at 0x48" }
    Write-Host "OK: $target (ADS1115): the link's frames, 'L' LEDs, 'B' button; 'U' $reference / $vdd / $vpp mV with $($i2c.Count)"
    Write-Host "    transfers to the ADS1115 at 0x48 unanswered (the simulators have no ADS1115: nothing further to check)."
    exit 0
}

[void](Frame $frames 7 'E' 0)
$p = Frame $frames 8 'A' 16
if ((U32 $p 0) -ne 0 -or (U32 $p 4) -ne 4500 -or (U32 $p 8) -ne 2000 -or (U32 $p 12) -ne 0) { throw "'P' answered $(& $hex $p)" }
if ($frames.Count -ne 9) { throw "more frames than expected: $(Show $frames)" }
# the PWM outputs: none for the refused 'O'; during 'P' VPP up, VDD up, VDD off, VPP off for each of the 4 tries
$pwm = @($lines | Where-Object { $_ -match "\] GPIO[23] PWM " -and (At $_) -ge 650 } | ForEach-Object {
    $pin = $_ -replace '^.*\] GPIO(\d) PWM.*$', '$1'
    [pscustomobject]@{ At = (At $_); Event = "$pin $(if ($_ -match 'steady low') { 'off' } else { 'on' })" } })
$refused = @($pwm | Where-Object { $_.At -lt 700 -and $_.Event -match 'on' })
if ($refused.Count -ne 0) { throw "a PWM moved for the refused 'O'" }
$events = [Collections.Generic.List[string]]::new()
foreach ($e in $pwm | Where-Object { $_.At -ge 700 }) { if ($events.Count -eq 0 -or $events[$events.Count - 1] -ne $e.Event) { $events.Add($e.Event) } }
$order = ($events -join ", ")
if ($order -ne ((1..4 | ForEach-Object { "2 on, 3 on, 3 off, 2 off" }) -join ", ")) { throw "the PWMs during 'P': $order" }
$clocks = @($lines | Where-Object { $_ -match "\] GPIO10 high$" -and (At $_) -ge 700 }).Count
if ($clocks -ne 261) { throw "'P' clocked $clocks rising edges on GPIO10, not 261" }

# ---- the second run: 'C' and run mode ----
$file2 = Join-Path $out "steps45.bin"
$log2 = Join-Path $out "steps45.log"
$arguments = @('--adc', '26=0.8320V', '--adc', '27=0V')
$hertz = 3600000
foreach ($at in 300, 400, 500, 600, 700, 800, 900, 1000, 1100) { $arguments += @('--loop', "10,12=$hertz@$($at)ms"); $hertz += 100000 }
$arguments += (Sent 'C\x10\x01\x00\x00\x00\x88\x13\x00\x00\x00\x09\x3d\x00\x07\x00\x00\x00@300ms') +
    @('--input', '8=high', '--input', '8=low@2062ms') +
    (Sent 'C\x10\x03\x00\x00\x00\x88\x13\x00\x00\x00\x00\x00\x00\x00\x00\x00\x00@2050ms') +
    (Sent 'X\x04\x88\x13\x00\x00@2150ms') + @('--wave', '9=4800@2160ms', '--wave', '9=0@2165ms', '--send', '1=hello\n@2180ms') +
    (Sent 'D\x03hi\n@2200ms') + (Sent 'Q\x00@2230ms')
Run $file2 $log2 2300 $arguments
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
if (-not ($lines | Where-Object { $_ -match "\] GPIO3 PWM steady low" -and (At $_) -ge 2230 })) { throw "'Q' did not switch VDD off" }

Write-Host "OK: $target (ADC): the link's frames, 'L' LEDs, 'B' button; 'U' $reference / $vdd / $vpp mV; 'O' above the limit"
Write-Host "    refused with no PWM moved; 'P': 4 tries, each VPP then VDD up and VDD then VPP off, 261 clocks, nothing found."
Write-Host "    'C' IHRC -> trim $trim at $clock Hz (159 gates of 1 pass each); 'C' bandgap -> 0x$($value.ToString('X2')) ($($steps.Count) gates);"
Write-Host "    'X' -> 'Connected @9600 baud', 'hello' forwarded, 'hi' to UART1; 'Q' VDD off."
