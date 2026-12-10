# Times the engine's Padauk bit sequences on the classic ESP32 in ChipSharp's simulator (tools\bench: no DAC, no
# target). Prints each part's simulated time from chipsim's marker edges.
#   powershell -ExecutionPolicy Bypass -File tools\bench.ps1
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$chipsharp = Join-Path $repo ".tools\chipsharp\chipsharp.exe"
$chipsim = Join-Path $repo ".tools\chipsim\chipsim.exe"
dotnet build (Join-Path $repo "tools\bench") -c Release -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }
$out = Join-Path $repo "artifacts\bench"
& $chipsharp build (Join-Path $repo "tools\bench\bin\Release\net10.0\PadaukProgrammer.Bench.dll") -t esp32-devkitc -o $out | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { throw "chipsharp build failed" }
$edges = & $chipsim esp32 (Join-Path $out "PadaukProgrammer.Bench.rom.bin") --ms 400 |
    Select-String -Pattern '^\[\s*([0-9.]+) ms\] GPIO(4|16|17) (high|low)$' |
    ForEach-Object { [pscustomobject]@{ Ms = [double]$_.Matches[0].Groups[1].Value; Pin = $_.Matches[0].Groups[2].Value; Level = $_.Matches[0].Groups[3].Value } }
function Span($pin) {
    $high = $edges | Where-Object { $_.Pin -eq $pin -and $_.Level -eq "high" } | Select-Object -First 1
    $low = $edges | Where-Object { $_.Pin -eq $pin -and $_.Level -eq "low" -and $_.Ms -gt $high.Ms } | Select-Object -First 1
    return $low.Ms - $high.Ms
}
$read = Span "4"; $write = Span "16"; $key = Span "17"
"256 words read:   {0,8:0.000} ms  ({1:0.0} us a word, {2:0.00} us a clock)" -f $read, ($read * 1000 / 256), ($read * 1000 / 256 / 28)
"64 blocks written: {0,7:0.000} ms  ({1:0.0} us a block; 255 us of it the write clocks and delays)" -f $write, ($write * 1000 / 64)
"a key + answer:    {0,7:0.000} ms  (49 clocks)" -f $key
"a full PFS154 (2048 words): read {0:0} ms of bits; write (512 blocks) {1:0} ms of bits and pulses" -f ($read * 8), ($write * 8)
