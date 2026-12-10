# Padauk programmer. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
#
# Talks to the programmer on a serial port the way easypdkprog does, for the commands easypdkprog itself never sends:
# 'I' (the version), 'L' (the LEDs, one after the other) and 'B' (the button, for 10 seconds).
#   powershell -ExecutionPolicy Bypass -File tools\link-test.ps1 -Port COM6
#   powershell -ExecutionPolicy Bypass -File tools\link-test.ps1 -SelfTest      (no port: checks the script's framing)
# The port opens at 115200 with DTR and RTS off. If opening it resets the board (its LEDs flash once), the script waits
# 1.5 s for it to start again before it asks anything.
param(
    [string]$Port,
    [switch]$SelfTest
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "pdklink.ps1")

if ($SelfTest) {
    $version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.6 PROTO:1.3`n")
    $fake = New-FakeProgrammerPort ((New-ProgrammerAnswer 'A' $version) + (New-ProgrammerAnswer 'A') + (New-ProgrammerAnswer 'A' ([byte[]](1))))
    $i = Get-ProgrammerVersion $fake
    $l = Invoke-ProgrammerCommand $fake 'L' ([byte[]](5))
    $b = Invoke-ProgrammerCommand $fake 'B'
    $sent = ($fake.Written | ForEach-Object { $_.ToString("X2") }) -join " "
    if ($sent -ne "49 00 4C 01 05 42 00") { throw "sent $sent" }
    if ($i -notmatch '^FREE-PDK EASY PROG - HW:9\.1 SW:0\.6 PROTO:1\.3$') { throw "version: $i" }
    if ($l.Type -ne 'A' -or $l.Payload.Length -ne 0) { throw "L" }
    if ($b.Type -ne 'A' -or $b.Payload.Length -ne 1 -or $b.Payload[0] -ne 1) { throw "B" }
    Write-Host "self-test OK: frames out 49 00 / 4C 01 05 / 42 00, answers read back"
    return
}

if (-not $Port) { throw "Give the programmer's port: -Port COM6 (or -SelfTest)." }
$serial = Open-Programmer $Port
try {
    Write-Host "'I' -> $(Get-ProgrammerVersion $serial)"

    foreach ($mask in 1, 2, 4, 7, 0) {
        $answer = Invoke-ProgrammerCommand $serial 'L' ([byte[]]($mask))
        Write-Host ("'L' {0} -> {1}  (LED 1 {2}, LED 2 {3}, LED 3 {4})" -f $mask, $answer.Type,
            $(if ($mask -band 1) { "on" } else { "off" }), $(if ($mask -band 2) { "on" } else { "off" }),
            $(if ($mask -band 4) { "on" } else { "off" }))
        Start-Sleep -Milliseconds 700
    }

    Write-Host "'B' for 10 s: press and release the button..."
    $last = -1
    $end = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $end) {
        $answer = Invoke-ProgrammerCommand $serial 'B'
        $pressed = $answer.Payload[0]
        if ($pressed -ne $last) {
            Write-Host ("'B' -> {0}: {1}" -f $answer.Type, $(if ($pressed) { "pressed" } else { "released" }))
            $last = $pressed
        }
        Start-Sleep -Milliseconds 50
    }
}
finally {
    $serial.Close()
}
