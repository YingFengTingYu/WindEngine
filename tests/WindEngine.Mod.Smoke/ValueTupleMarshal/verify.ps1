param(
    [string]$OutputDirectory,
    [string]$DotNetX64 = (Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'),
    [string]$DotNetX86 = (Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe'),
    [string]$LeanClrFixtureRoot,
    [string]$WindRunner
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-value-tuple-marshal/verification' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$expected = Get-Content -Raw (Join-Path $PSScriptRoot 'marshal.json') | ConvertFrom-Json -AsHashtable
$flags = @('-c', 'Release', '--nologo', '-v:q', '-p:NuGetAudit=false')
& $DotNetX64 build (Join-Path $PSScriptRoot 'ValueTupleMarshal.csproj') --artifacts-path (Join-Path $out 'guest') @flags
if ($LASTEXITCODE) { throw 'ValueTuple Marshal guest build failed.' }
if ($WindRunner) {
    $runner = (Resolve-Path -LiteralPath $WindRunner).Path
} else {
    & $DotNetX64 build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path (Join-Path $out 'runner') @flags
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $runner = Join-Path $out 'runner/bin/WindRunner/release/WindRunner.dll'
}

function Get-ExpectedRows([string]$Architecture, [string]$Runtime) {
    foreach ($line in $expected.desktopX64) {
        $name, $value = $line.Split('|', 2)
        if ($Architecture -eq 'x86' -and $expected.x86Overrides.Contains($name)) {
            $value = $expected.x86Overrides[$name]
        }
        if ($Runtime -eq 'clr11' -and $expected.clr11Overrides.Contains($name)) {
            $value = $expected.clr11Overrides[$name]
        }
        if ($Runtime -eq 'lean' -and $expected.leanOverrides.Contains($name)) {
            $value = $expected.leanOverrides[$name]
        }
        "$name|$value"
    }
    if ($Runtime -eq 'lean') { 'ok!' }
}

function Assert-Rows($Replay, [string[]]$Rows, [string]$Key) {
    if ($Replay.exit -ne 0 -or $Replay.errorText -or ($Replay.lines -join "`n") -cne ($Rows -join "`n")) {
        throw "$Key observations differ. See $out/$Key.stdout.log and stderr log."
    }
}

$hosts = [ordered]@{ x64 = $DotNetX64; x86 = $DotNetX86 }
$report = [ordered]@{
    windRunner = $runner
    windVmSha256 = Get-ReplayDigest (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')
    guestSha256 = [ordered]@{}
    replays = [ordered]@{}
}
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $out "guest/bin/ValueTupleMarshal/release_$framework/ValueTupleMarshal.dll"
    $report.guestSha256[$framework] = Get-ReplayDigest $guest
    foreach ($arch in $hosts.Keys) {
        $dotnet = $hosts[$arch]
        foreach ($runtime in 'clr10', 'clr11') {
            $key = "$framework.$arch.$runtime"
            $replay = Invoke-ReplayProcess $dotnet @('--fx-version', $expected[$runtime], $guest) $out (Join-Path $out $key)
            if ($framework -eq 'net11.0' -and $runtime -eq 'clr10') {
                if ($replay.exit -eq 0 -or $replay.errorText -notmatch "FileNotFoundException:.*System\.Runtime, Version=11\.0\.0\.0") {
                    throw "$key did not report the expected framework assembly load error. See $out/$key.stderr.log."
                }
                $report.replays[$key] = 'System.Runtime 11.0.0.0 unavailable'
                continue
            }
            $rows = @(Get-ExpectedRows $arch $runtime)
            Assert-Rows $replay $rows $key
            $report.replays[$key] = $rows.Count
        }
        $key = "$framework.$arch.wind"
        $replay = Invoke-ReplayProcess $dotnet @('--fx-version', $expected.clr10, $runner, $guest, 'ValueTupleMarshal', 'Observe', 'default') $out (Join-Path $out $key)
        $rows = @(Get-ExpectedRows $arch 'clr10')
        Assert-Rows $replay $rows $key
        $report.replays[$key] = $rows.Count
    }
}

if ($LeanClrFixtureRoot) {
    $archives = Join-Path (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path 'archives'
    $pin = Get-Content -Raw (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
    $cli = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($pin.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    if ($pin.revision -cne $expected.leanRevision -or (Get-ReplayDigest $cli) -cne $pin.cliSha256 -or
        (Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')) -cne $pin.coreLibSha256) {
        throw 'Unexpected LeanCLR interpreter or library image.'
    }
    $guest = Join-Path $out 'guest/bin/ValueTupleMarshal/release_net10.0/ValueTupleMarshal.dll'
    $key = 'net10.0.x64.lean'
    $replay = Invoke-ReplayProcess $cli @('-l', (Split-Path $guest), '-l', $bcl, '-e', 'ValueTupleMarshal::Observe', 'ValueTupleMarshal') $out (Join-Path $out $key)
    $rows = @(Get-ExpectedRows 'x64' 'lean')
    Assert-Rows $replay $rows $key
    $report.replays[$key] = $rows.Count - 1
    $report.leanClr = [ordered]@{ revision = $pin.revision; cliSha256 = $pin.cliSha256; coreLibSha256 = $pin.coreLibSha256 }
}

$report | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $out 'comparison.json')
Write-Output "$($expected.desktopX64.Count) Marshal observations met the recorded outcomes. See $out/comparison.json."
