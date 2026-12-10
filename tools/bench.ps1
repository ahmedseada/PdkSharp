# Times the engine's Padauk bit sequences on the classic ESP32 in ChipSharp's simulator (tools\bench: no DAC, no
# target). Prints each part's simulated time from chipsim's marker edges, and checks the write pulses: the flash ones
# (512, 15-17 us) and the OTP ones (256 on PA4, 30-32 us, each while the clock is high).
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
    Select-String -Pattern '^\[\s*([0-9.]+) ms\] GPIO(4|16|17|2|18|21) (high|low)$' |
    ForEach-Object { [pscustomobject]@{ Ms = [double]$_.Matches[0].Groups[1].Value; Pin = $_.Matches[0].Groups[2].Value; Level = $_.Matches[0].Groups[3].Value } }
function Span($pin) {
    $high = $edges | Where-Object { $_.Pin -eq $pin -and $_.Level -eq "high" } | Select-Object -First 1
    $low = $edges | Where-Object { $_.Pin -eq $pin -and $_.Level -eq "low" -and $_.Ms -gt $high.Ms } | Select-Object -First 1
    return $low.Ms - $high.Ms
}
$read = Span "4"; $write = Span "16"; $key = Span "17"; $otp = Span "2"
# the flash write pulses: the clock's highs of 10 us or more inside GPIO16's span (a bit's clock is about 5 us)
$start = ($edges | Where-Object { $_.Pin -eq "16" -and $_.Level -eq "high" } | Select-Object -First 1).Ms
$rose = 0.0; $pulses = [Collections.Generic.List[double]]::new()
foreach ($e in $edges | Where-Object { $_.Pin -eq "18" -and $_.Ms -ge $start -and $_.Ms -le $start + $write }) {
    if ($e.Level -eq "high") { $rose = $e.Ms } elseif ($rose -gt 0) { $us = ($e.Ms - $rose) * 1000; if ($us -ge 10) { $pulses.Add($us) }; $rose = 0.0 }
}
$flash = ($pulses | Measure-Object -Minimum -Maximum)
if ($pulses.Count -ne 512 -or $flash.Minimum -lt 14.5 -or $flash.Maximum -gt 17.5) {
    throw "the flash write pulses: $($pulses.Count), $($flash.Minimum) to $($flash.Maximum) us (512 of 15 us expected)"
}
# the OTP write: PA4's highs inside GPIO2's span, each 30 us and each while the clock (GPIO18) is high
$start = ($edges | Where-Object { $_.Pin -eq "2" -and $_.Level -eq "high" } | Select-Object -First 1).Ms
$inside = @($edges | Where-Object { $_.Ms -ge $start -and $_.Ms -le $start + $otp -and $_.Pin -in "18", "21" })
$clockHigh = $false; $toggles = 0; $widths = [Collections.Generic.List[double]]::new(); $rose = 0.0
foreach ($e in $inside) {
    if ($e.Pin -eq "18") { $clockHigh = $e.Level -eq "high"; continue }
    if ($e.Level -eq "high") {
        if (-not $clockHigh) { throw "PA4 rose at $($e.Ms) ms with the clock low" }
        $toggles++; $rose = $e.Ms
    } elseif ($rose -gt 0) { $widths.Add(($e.Ms - $rose) * 1000); $rose = 0.0 }
}
if ($toggles -ne 256) { throw "the OTP write toggled PA4 $toggles times, not 256" }
$wide = ($widths | Measure-Object -Minimum -Maximum)
if ($wide.Minimum -lt 29.5 -or $wide.Maximum -gt 32.5) { throw "PA4's write pulses were $($wide.Minimum) to $($wide.Maximum) us, not 30" }
"256 words read:   {0,8:0.000} ms  ({1:0.0} us a word, {2:0.00} us a clock)" -f $read, ($read * 1000 / 256), ($read * 1000 / 256 / 28)
"64 blocks written: {0,7:0.000} ms  ({1:0.0} us a block; 512 write pulses of {2:0}-{3:0} us)" -f $write, ($write * 1000 / 64), $flash.Minimum, $flash.Maximum
"a key + answer:    {0,7:0.000} ms  (49 clocks)" -f $key
"32 OTP blocks:     {0,7:0.000} ms  ({1:0.0} us a block; 256 PA4 pulses of {2:0}-{3:0} us, each with the clock high)" -f $otp, ($otp * 1000 / 32), $wide.Minimum, $wide.Maximum
"a full PFS154 (2048 words): read {0:0} ms of bits; write (512 blocks) {1:0} ms of bits and pulses" -f ($read * 8), ($write * 8)
