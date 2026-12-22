# PdkSharp. Copyright (C) 2026 Ahmed Seada. GPL-3.0-or-later: see LICENSE.
#
# The PC's side of the Easy PDK protocol, for the tools in this folder (dot-source it: . "$PSScriptRoot\pdklink.ps1").
# A frame out is [command][length][payload]; an answer in is [type][length low][length high][payload]; numbers are
# little-endian, voltages millivolts.

# Opens the programmer's serial port at 115200, DTR on and RTS off (as easypdkprog opens it), and waits 1.5 s in case
# opening it reset the board. DTR on: the Pico's and the RP2350-Zero's USB builds send only while a program on the PC
# holds DTR or RTS on (ChipSharp's ConsolePort on a CDC serial port drops what it writes without), and DTR alone does
# not reset an ESP32-DevKitC (its auto-reset needs RTS on and DTR off: the README's "Talking to easypdkprog").
function Open-Programmer([string]$Port) {
    $serial = [IO.Ports.SerialPort]::new($Port, 115200, [IO.Ports.Parity]::None, 8, [IO.Ports.StopBits]::One)
    $serial.DtrEnable = $true
    $serial.RtsEnable = $false
    $serial.ReadTimeout = 2000
    $serial.Open()
    Write-Host "Opened $Port at 115200 (DTR on, RTS off). Waiting 1.5 s in case that reset the board..."
    Start-Sleep -Milliseconds 1500
    $serial.DiscardInBuffer()
    return $serial
}

# One command out and its answer in: an object with Type ('A', 'E') and Payload (bytes).
function Invoke-ProgrammerCommand($io, [char]$command, [byte[]]$payload = @()) {
    $frame = New-Object byte[] (2 + $payload.Length)
    $frame[0] = [byte]$command
    $frame[1] = [byte]$payload.Length
    [Array]::Copy($payload, 0, $frame, 2, $payload.Length)
    $io.Write($frame, 0, $frame.Length)
    $header = Read-Exactly $io 3
    $data = Read-Exactly $io ($header[1] + 256 * $header[2])
    return [pscustomobject]@{ Type = [char]$header[0]; Payload = $data }
}

function Read-Exactly($io, [int]$count) {
    $buffer = New-Object byte[] $count
    $got = 0
    while ($got -lt $count) {
        $read = $io.Read($buffer, $got, $count - $got)   # a SerialPort throws TimeoutException after ReadTimeout
        if ($read -le 0) { throw "the programmer stopped answering" }
        $got += $read
    }
    return , $buffer
}

# 'I': the version text.
function Get-ProgrammerVersion($io) {
    $answer = Invoke-ProgrammerCommand $io 'I'
    if ($answer.Type -ne 'A') { throw "'I' answered '$($answer.Type)'" }
    return [Text.Encoding]::ASCII.GetString($answer.Payload).TrimEnd()
}

# 'O': VDD and VPP in volts; true when the programmer set them, false when it refused (then both are off). -IcId adds
# an IC's id as a third u32: the PMS150G's (0x639, 1593) lets VDD go up to 6.6 V instead of 6.0 V, for the meter check of
# its write's VDD; no other id changes anything.
function Set-ProgrammerVoltages($io, [double]$Vdd, [double]$Vpp, [int]$IcId = -1) {
    $payload = [BitConverter]::GetBytes([uint32][Math]::Round($Vdd * 1000)) + [BitConverter]::GetBytes([uint32][Math]::Round($Vpp * 1000))
    if ($IcId -ge 0) { $payload += [BitConverter]::GetBytes([uint32]$IcId) }
    return (Invoke-ProgrammerCommand $io 'O' ([byte[]]$payload)).Type -eq 'A'
}

# 'U': the reference, VDD and VPP as the programmer measures them, in volts.
function Get-ProgrammerVoltages($io) {
    $answer = Invoke-ProgrammerCommand $io 'U'
    if ($answer.Type -ne 'A' -or $answer.Payload.Length -lt 12) { throw "'U' answered '$($answer.Type)'" }
    $p = $answer.Payload
    return [pscustomobject]@{
        Reference = [BitConverter]::ToUInt32($p, 0) / 1000.0
        Vdd       = [BitConverter]::ToUInt32($p, 4) / 1000.0
        Vpp       = [BitConverter]::ToUInt32($p, 8) / 1000.0
    }
}

# A fake port for the tools' self-tests: what it is written is kept in .Written, what it gives back comes from the
# answers given (all the bytes the programmer would send, in order).
function New-FakeProgrammerPort([byte[]]$Answers) {
    $fake = [pscustomobject]@{ Written = [Collections.Generic.List[byte]]::new(); Answer = [Collections.Generic.Queue[byte]]::new() }
    $fake | Add-Member ScriptMethod Write { param($b, $o, $n) for ($i = 0; $i -lt $n; $i++) { $this.Written.Add($b[$o + $i]) } }
    $fake | Add-Member ScriptMethod Read { param($b, $o, $n) $k = 0; while ($k -lt $n -and $this.Answer.Count -gt 0) { $b[$o + $k] = $this.Answer.Dequeue(); $k++ }; $k }
    foreach ($b in $Answers) { $fake.Answer.Enqueue($b) }
    return $fake
}

# An answer's bytes, for the self-tests: [type][length low][length high][payload].
function New-ProgrammerAnswer([char]$Type, [byte[]]$Payload = @()) {
    return [byte[]](@([byte]$Type, [byte]($Payload.Length -band 0xFF), [byte]($Payload.Length -shr 8)) + $Payload)
}
