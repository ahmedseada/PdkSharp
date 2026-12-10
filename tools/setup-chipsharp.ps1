# Builds the chipsharp tool and chipsim from the ChipSharp checkout next to this repository (..\ChipSharp, or
# -ChipSharp <folder>) and installs them into this repository's .tools folder, NOT as the user's global .NET tool:
#   .tools\chipsharp\chipsharp.exe   the compiler (a local .NET tool install, --tool-path)
#   .tools\chipsim\chipsim.exe       ChipSharp's simulator (ChipSharp.Simulators), for the emulator checks
# The ChipSharp commit used is written to .tools\chipsharp-commit.txt. Run it again whenever ChipSharp changes: the tool
# must come from the same ChipSharp commit as the ChipSharp.Hardware this repository's projects reference.
#   powershell -ExecutionPolicy Bypass -File tools\setup-chipsharp.ps1 [-ChipSharp D:\Projects\Embedded\ChipSharp]
param([string]$ChipSharp)
$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
if (-not $ChipSharp) { $ChipSharp = Join-Path (Split-Path $repo -Parent) "ChipSharp" }
$tools = Join-Path $repo ".tools"
$nupkg = Join-Path $tools "nupkg"
$toolPath = Join-Path $tools "chipsharp"
$chipsim = Join-Path $tools "chipsim"
New-Item -ItemType Directory -Force $nupkg, $toolPath, $chipsim | Out-Null

$commit = (git -C $ChipSharp rev-parse --short HEAD).Trim()
$props = [xml][IO.File]::ReadAllText((Join-Path $ChipSharp "Directory.Build.props"))
$prefix = @($props.Project.PropertyGroup | ForEach-Object { $_.VersionPrefix } | Where-Object { $_ })[0]
$version = "$prefix-dev.$((Get-Date).ToUniversalTime().ToString('yyMMddHHmm'))"

dotnet pack (Join-Path $ChipSharp "src\ChipSharp.Cli") -c Release -nologo "-p:Version=$version" -o $nupkg
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (Test-Path (Join-Path $toolPath "chipsharp.exe")) {
    dotnet tool uninstall ChipSharp --tool-path $toolPath | Out-Null
}
dotnet tool install ChipSharp --version $version --tool-path $toolPath --add-source $nupkg --ignore-failed-sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet build (Join-Path $ChipSharp "src\ChipSharp.Simulators") -c Release -nologo -o $chipsim
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Set-Content -Encoding utf8 (Join-Path $tools "chipsharp-commit.txt") "ChipSharp $commit, chipsharp $version"
Write-Host "chipsharp $version (ChipSharp $commit) in $toolPath; chipsim in $chipsim"
