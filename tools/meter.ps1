# PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
#
# Sets VDD and VPP with 'O' and shows what the programmer measures with 'U', for checking the analog stage with a
# multimeter (easypdkprog has no command for either). NO CHIP IN THE SOCKET while doing this.
#
#   powershell -ExecutionPolicy Bypass -File tools\meter.ps1 -Port COM6 -Sweep
#       walks through the checklist's voltages (README.md, "Step 2: meter checks"): each is set, its readback shown
#       live; read your meter, then Enter for the next one, Esc to stop. Both supplies go off at the end.
#   powershell -ExecutionPolicy Bypass -File tools\meter.ps1 -Port COM6 -Vdd 5.0 -Vpp 8.5
#       sets those two (volts) and shows the readback until Enter or Esc, then switches both off.
#   ... -Port COM6 -Vdd 2.5 -Once          sets, prints one readback, switches off
#   ... -Port COM6 -Vdd 6.5 -Vpp 6.5 -Pms150g
#                                          the PMS150G's write voltages: with -Pms150g the 'O' names the PMS150G (its id,
#                                          0x639), which alone lets VDD go above 6.0 V, up to 6.6 V (README, "The PMS150G")
#   ... -Port COM6 -Leds 7                 LEDs (bit 0 LED 1, bit 1 LED 2, bit 2 LED 3)
#   ... -Port COM6 -Button                 the button's state for 10 s
#   ... -SelfTest                          no port: checks the script's frames against canned answers
#
# The programmer switches the supplies off by itself 5 s after the PC goes quiet; this script asks 'U' every 250 ms,
# which keeps them on while it watches. It also switches them off when it ends (Enter, Esc, Ctrl+C, an error).
param(
    [string]$Port,
    [switch]$Sweep,
    [double]$Vdd = 0,
    [double]$Vpp = 0,
    [switch]$Once,
    [int]$Leds = -1,
    [switch]$Button,
    [switch]$Pms150g,
    [switch]$SelfTest
)
# the PMS150G's id, sent with -Pms150g as 'O''s third u32 (-1: none)
$IcId = if ($Pms150g) { 0x639 } else { -1 }
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "pdklink.ps1")

# The checklist: each VDD alone, each VPP alone, then two pairs. The table's voltages for the PFS154, PFS173 and
# PMS150C (easypdkprog's fpdkicdata.c) and the probe's.
$SweepSteps = @(
    @(2.0, 0), @(2.5, 0), @(3.0, 0), @(4.3, 0), @(5.0, 0), @(5.8, 0),
    @(0, 4.5), @(0, 5.5), @(0, 6.5), @(0, 8.0), @(0, 8.5), @(0, 9.0), @(0, 10.5),
    @(2.5, 5.5), @(5.8, 8.5)
)

function Format-Readback($wanted, $measured) {
    "VDD {0,5:0.00} V -> measured {1,6:0.000} V   VPP {2,5:0.00} V -> measured {3,6:0.000} V" -f `
        $wanted[0], $measured.Vdd, $wanted[1], $measured.Vpp
}

# Sets the pair; then shows the readback every 250 ms until Enter (true: go on) or Esc (false: stop).
function Watch-Voltages($io, [double]$vdd, [double]$vpp) {
    if (-not (Set-ProgrammerVoltages $io $vdd $vpp $IcId)) {
        Write-Host ("VDD {0:0.00} V, VPP {1:0.00} V: REFUSED. Both supplies are off. Above the board's limits (6.0 V, 11.0 V; 6.6 V VDD with -Pms150g), or not reached: is +15 V there, are the dividers wired?" -f $vdd, $vpp)
        return $false
    }

    while ($true) {
        $line = Format-Readback @($vdd, $vpp) (Get-ProgrammerVoltages $io)
        Write-Host -NoNewline ("`r" + $line + "   [Enter: next, Esc: stop] ")
        $end = (Get-Date).AddMilliseconds(250)
        while ((Get-Date) -lt $end) {
            if ([Console]::KeyAvailable) {
                $key = [Console]::ReadKey($true).Key
                if ($key -eq [ConsoleKey]::Enter) { Write-Host ""; return $true }
                if ($key -eq [ConsoleKey]::Escape) { Write-Host ""; return $false }
            }
            Start-Sleep -Milliseconds 20
        }
    }
}

if ($SelfTest) {
    $version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.8 PROTO:1.3`n")
    $u = [BitConverter]::GetBytes([uint32]3300) + [BitConverter]::GetBytes([uint32]4987) + [BitConverter]::GetBytes([uint32]3)
    $fake = New-FakeProgrammerPort ((New-ProgrammerAnswer 'A' $version) + (New-ProgrammerAnswer 'A') +
        (New-ProgrammerAnswer 'A' ([byte[]]$u)) + (New-ProgrammerAnswer 'A') + (New-ProgrammerAnswer 'E') +
        (New-ProgrammerAnswer 'A'))
    $null = Get-ProgrammerVersion $fake
    if (-not (Set-ProgrammerVoltages $fake 5.0 0)) { throw "O refused" }
    $readback = Get-ProgrammerVoltages $fake
    if (-not (Set-ProgrammerVoltages $fake 0 0)) { throw "O 0 0 refused" }
    if (Set-ProgrammerVoltages $fake 7.0 0) { throw "an 'E' answer was taken as success" }
    # -Pms150g: the PMS150G's write voltages, 6500/6500 mV, with its id (0x639) as 'O''s third u32
    if (-not (Set-ProgrammerVoltages $fake 6.5 6.5 0x639)) { throw "O 6500/6500 with the PMS150G's id refused" }
    $sent = ($fake.Written | ForEach-Object { $_.ToString("X2") }) -join " "
    $expected = "49 00 4F 08 88 13 00 00 00 00 00 00 55 00 4F 08 00 00 00 00 00 00 00 00 4F 08 58 1B 00 00 00 00 00 00 " +
        "4F 0C 64 19 00 00 64 19 00 00 39 06 00 00"
    if ($sent -ne $expected) { throw "sent $sent" }
    if ($readback.Reference -ne 3.3 -or $readback.Vdd -ne 4.987 -or $readback.Vpp -ne 0.003) { throw "U read as $readback" }
    Write-Host "self-test OK: 'O' 5000/0 mV, 'U' read as 3.300/4.987/0.003 V, 'O' 0/0, an 'E' answer taken as a refusal, 'O' 6500/6500 mV with the PMS150G's id"
    Write-Host ("  as shown: " + (Format-Readback @(5.0, 0) $readback))
    return
}

if (-not $Port) { throw "Give the programmer's port: -Port COM6 (or -SelfTest)." }
$serial = Open-Programmer $Port
try {
    Write-Host "Programmer: $(Get-ProgrammerVersion $serial)"
    if ($Leds -ge 0) {
        Write-Host "'L' $Leds -> $((Invoke-ProgrammerCommand $serial 'L' ([byte[]]($Leds))).Type)"
    }
    elseif ($Button) {
        $last = -1
        $end = (Get-Date).AddSeconds(10)
        Write-Host "The button for 10 s: press and release it..."
        while ((Get-Date) -lt $end) {
            $pressed = (Invoke-ProgrammerCommand $serial 'B').Payload[0]
            if ($pressed -ne $last) { Write-Host $(if ($pressed) { "pressed" } else { "released" }); $last = $pressed }
            Start-Sleep -Milliseconds 50
        }
    }
    elseif ($Sweep) {
        Write-Host "NO CHIP IN THE SOCKET. Read each voltage with the meter (VDD: socket pin 5 to pin 12; VPP: pin 8 to pin 12)."
        foreach ($step in $SweepSteps) {
            if (-not (Watch-Voltages $serial $step[0] $step[1])) { break }
        }
    }
    elseif ($Once) {
        if (Set-ProgrammerVoltages $serial $Vdd $Vpp $IcId) {
            Start-Sleep -Milliseconds 100
            Write-Host (Format-Readback @($Vdd, $Vpp) (Get-ProgrammerVoltages $serial))
        }
        else {
            Write-Host "REFUSED: both supplies are off."
        }
    }
    else {
        $null = Watch-Voltages $serial $Vdd $Vpp
    }
}
finally {
    try { $null = Set-ProgrammerVoltages $serial 0 0; Write-Host "Both supplies off." } catch { Write-Host "Could not switch the supplies off: $_ (the programmer does it by itself after 5 s)" }
    $serial.Close()
}
