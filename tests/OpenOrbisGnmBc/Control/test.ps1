#requires -Version 7.3
[CmdletBinding()]
param(
    [string] $Output = "$PSScriptRoot/../../../artifacts/gnm-bc/$(Get-Date -Format yyyyMMdd-HHmmss-fff)",
    [string] $Port = $env:OPENORBIS_SDK,
    [string] $Emulator = $env:SHADPS4,
    [switch] $NegativeControl
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$Port) { throw 'Supply the OpenOrbis SDK with -Port.' }
$Port = (Resolve-Path -LiteralPath $Port).Path
# The pure C control needs the complete LLVM distribution, including llvm-readelf.
if (!$env:OO_PS4_TOOLCHAIN -and (Test-Path -LiteralPath "$Port/activate.ps1")) {
    . "$Port/activate.ps1"
}
$runner = if (Test-Path -LiteralPath "$Port/run-shadps4.ps1") { "$Port/run-shadps4.ps1" }
          else { "$Port/eng/run-shadps4.ps1" }
$runner = (Resolve-Path -LiteralPath $runner).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Choose a new BC control output directory.' }
$logs = [IO.Directory]::CreateDirectory("$Output/logs").FullName
$run = @{ TimeoutSeconds = 45 }
if ($Emulator) { $run.Emulator = $Emulator }

& "$PSScriptRoot/build.ps1" -Out "$Output/control-build"
$run.Eboot = "$Output/control-build/eboot.bin"
& $runner @run -Output "$Output/control" -Readback -Expect 'GNM BC PASS 8 formats 56 samples 1 flip'
& $runner @run -Output "$Output/mips" -Readback -GameArguments '--mips' -Expect 'GNM mips PASS 9 formats 70 samples 1920x1080'
Copy-Item -LiteralPath "$Output/mips/result.json" -Destination "$logs/mips-control.json"
Copy-Item -LiteralPath "$Output/mips/guest.log" -Destination "$logs/mips-control.log"
Copy-Item -LiteralPath "$Output/control-build/readelf.txt" -Destination "$logs/control-readelf.txt"
Copy-Item -LiteralPath "$Output/control/result.json" -Destination "$logs/control.json"
Copy-Item -LiteralPath "$Output/control/guest.log" -Destination "$logs/control.log"
Get-Content -LiteralPath "$Output/control/user/log/shad_log.txt" |
    Where-Object { $_ -match 'GPU_(Model|Vulkan_Driver|Vulkan_Version):|RegisterBuffers: startIndex|Compiling (fs|vs) shader|Compiling graphics pipeline|process\.cpp:\d+ exit:|Exiting with status code' } |
    ForEach-Object { $_.TrimEnd() } |
    Set-Content -LiteralPath "$logs/control-renderer.log"

$frame = [IO.File]::ReadAllBytes("$Output/control/user/data/gnm-bc.rgba")
if ($frame.Length -ne 1280 * 720 * 4) { throw 'Incomplete BC frame.' }
$counts = [ordered]@{}
foreach ($format in 'bc1','bc2','bc3','bc4','bc5','bc6h-ufloat','bc7','bc6h-sfloat') {
    $counts[$format] = [ordered]@{ samples = 0; exact = 0; maxChannelError = 0 }
}
$pattern = 'GNM BC (\S+) (\S+) x=(\d+) y=(\d+) expected=([0-9a-f]{8}) actual=([0-9a-f]{8})'
$samples = @(Select-String -LiteralPath "$logs/control.log" -Pattern $pattern)
$exact = 0
foreach ($sample in $samples) {
    $fields = $sample.Matches[0].Groups
    $stats = $counts[$fields[1].Value]
    $offset = 4 * ([int]$fields[3].Value + 1280 * [int]$fields[4].Value)
    $expected = [Convert]::ToUInt32($fields[5].Value, 16)
    $actual = [Convert]::ToUInt32($fields[6].Value, 16)
    if ([BitConverter]::ToUInt32($frame, $offset) -ne $actual) { throw 'Captured BC frame disagrees with guest log.' }
    $stats.samples++
    if ($expected -eq $actual) { $stats.exact++; $exact++ }
    foreach ($shift in 0,8,16,24) {
        $errorUnits = [Math]::Abs([int](($expected -shr $shift) -band 255) - [int](($actual -shr $shift) -band 255))
        if ($errorUnits -gt 1) { throw 'BC sample exceeds one unit of channel rounding.' }
        $stats.maxChannelError = [Math]::Max($stats.maxChannelError, $errorUnits)
    }
}
foreach ($format in $counts.Keys) {
    if ($counts[$format].samples -ne 7) { throw "Incomplete BC sample set for $format." }
}

if ($NegativeControl) {
    # Run the exact same binary with shadPS4 GPU readback disabled.
    & $runner @run -Output "$Output/disabled" -ExpectedExitCode 2 -Expect 'GNM BC FAIL pixel mismatches='
    $positive = Get-Content -LiteralPath "$logs/control.json" -Raw | ConvertFrom-Json
    $negative = Get-Content -LiteralPath "$Output/disabled/result.json" -Raw | ConvertFrom-Json
    if ($positive.imageSha256 -ne $negative.imageSha256 -or !$positive.readback -or $negative.readback) {
        throw 'Expected identical BC executables and different GPU readback settings.'
    }
    Copy-Item -LiteralPath "$Output/disabled/result.json" -Destination "$logs/control-disabled.json"
    Copy-Item -LiteralPath "$Output/disabled/guest.log" -Destination "$logs/control-disabled.log"
}
[ordered]@{
    samples = $samples.Count
    exact = $exact
    formats = $counts
    rgba8Sha256 = (Get-FileHash -LiteralPath "$Output/control/user/data/gnm-bc.rgba").Hash.ToLowerInvariant()
    mipsRgba8Sha256 = (Get-FileHash -LiteralPath "$Output/mips/user/data/gnm-mips.rgba").Hash.ToLowerInvariant()
    negativeControl = [bool]$NegativeControl
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$logs/control-summary.json"
Write-Host "GNM BC native control passed $($samples.Count) samples ($exact exact)."
