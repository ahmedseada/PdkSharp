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

# One frame out ([command][length][payload]) and its answer in ([type][length low][length high][payload]).
function Invoke-Command($io, [char]$command, [byte[]]$payload = @()) {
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
        $got += $io.Read($buffer, $got, $count - $got)   # a SerialPort throws TimeoutException after ReadTimeout
    }
    return , $buffer
}

if ($SelfTest) {
    # a fake port: what it is written is kept, what it gives back is a queue of canned answers
    $fake = [pscustomobject]@{ Written = [Collections.Generic.List[byte]]::new(); Answer = [Collections.Generic.Queue[byte]]::new() }
    $fake | Add-Member ScriptMethod Write { param($b, $o, $n) for ($i = 0; $i -lt $n; $i++) { $this.Written.Add($b[$o + $i]) } }
    $fake | Add-Member ScriptMethod Read { param($b, $o, $n) $k = 0; while ($k -lt $n -and $this.Answer.Count -gt 0) { $b[$o + $k] = $this.Answer.Dequeue(); $k++ }; $k }
    $version = [Text.Encoding]::ASCII.GetBytes("FREE-PDK EASY PROG - HW:9.1 SW:0.1 PROTO:1.3`n")
    foreach ($b in [byte[]](0x41, $version.Length, 0) + $version + [byte[]](0x41, 0, 0, 0x41, 1, 0, 1)) { $fake.Answer.Enqueue($b) }
    $i = Invoke-Command $fake 'I'
    $l = Invoke-Command $fake 'L' ([byte[]](5))
    $b = Invoke-Command $fake 'B'
    $sent = ($fake.Written | ForEach-Object { $_.ToString("X2") }) -join " "
    if ($sent -ne "49 00 4C 01 05 42 00") { throw "sent $sent" }
    if ($i.Type -ne 'A' -or [Text.Encoding]::ASCII.GetString($i.Payload) -notmatch '^FREE-PDK EASY PROG - HW:9\.1 SW:0\.1 PROTO:1\.3\n$') { throw "version" }
    if ($l.Type -ne 'A' -or $l.Payload.Length -ne 0) { throw "L" }
    if ($b.Type -ne 'A' -or $b.Payload.Length -ne 1 -or $b.Payload[0] -ne 1) { throw "B" }
    Write-Host "self-test OK: frames out 49 00 / 4C 01 05 / 42 00, answers read back"
    return
}

if (-not $Port) { throw "Give the programmer's port: -Port COM6 (or -SelfTest)." }
$serial = [IO.Ports.SerialPort]::new($Port, 115200, [IO.Ports.Parity]::None, 8, [IO.Ports.StopBits]::One)
$serial.DtrEnable = $false
$serial.RtsEnable = $false
$serial.ReadTimeout = 1000
$serial.Open()
try {
    Write-Host "Opened $Port at 115200 (DTR and RTS off). Waiting 1.5 s in case that reset the board..."
    Start-Sleep -Milliseconds 1500
    $serial.DiscardInBuffer()

    $answer = Invoke-Command $serial 'I'
    Write-Host ("'I' -> {0}: {1}" -f $answer.Type, [Text.Encoding]::ASCII.GetString($answer.Payload).TrimEnd())

    foreach ($mask in 1, 2, 4, 7, 0) {
        $answer = Invoke-Command $serial 'L' ([byte[]]($mask))
        Write-Host ("'L' {0} -> {1}  (LED 1 {2}, LED 2 {3}, LED 3 {4})" -f $mask, $answer.Type,
            $(if ($mask -band 1) { "on" } else { "off" }), $(if ($mask -band 2) { "on" } else { "off" }),
            $(if ($mask -band 4) { "on" } else { "off" }))
        Start-Sleep -Milliseconds 700
    }

    Write-Host "'B' for 10 s: press and release the button..."
    $last = -1
    $end = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $end) {
        $answer = Invoke-Command $serial 'B'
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
