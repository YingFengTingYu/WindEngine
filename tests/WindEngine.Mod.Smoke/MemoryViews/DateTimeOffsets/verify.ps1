param(
    [string]$OutputDirectory,
    [string]$LeanClrFixtureRoot,
    [string]$WindRunner,
    [string]$DotnetX86 = (Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe'),
    [switch]$ReferenceOnly
)

$ErrorActionPreference = 'Stop'
if ($WindRunner -and $ReferenceOnly) { throw 'Supply either -WindRunner or -ReferenceOnly.' }
. (Join-Path $PSScriptRoot '../../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-memory-views/datetimeoffsets' }
if (!$LeanClrFixtureRoot) { $LeanClrFixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnet = (Get-Command dotnet).Source
$DotnetX86 = (Resolve-Path -LiteralPath $DotnetX86).Path
$flags = @('-c', 'Release', '--nologo', '-v:q', '-p:NuGetAudit=false')
$guestSdk = Join-Path $out 'guest-sdk'
& $dotnet build (Join-Path $PSScriptRoot 'DateTimeOffsets.csproj') --artifacts-path $guestSdk @flags
if ($LASTEXITCODE) { throw 'DateTimeOffset guest build failed.' }
if (!$WindRunner -and !$ReferenceOnly) {
    $runnerSdk = Join-Path $out 'runner-sdk'
    & $dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') --artifacts-path $runnerSdk @flags
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $WindRunner = Join-Path $runnerSdk 'bin/WindRunner/release/WindRunner.dll'
}

$baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
$archives = Join-Path (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path 'archives'
$lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$report = [ordered]@{
    sourceSha256 = Get-ReplayDigest (Join-Path $PSScriptRoot 'DateTimeOffsets.cs')
    leanClrRevision = $baseline.revision
    leanClrCliSha256 = Get-ReplayDigest $lean
    leanClrCoreLibSha256 = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
    desktopX64 = $dotnet
    desktopX86 = $DotnetX86
    frameworks = [ordered]@{}
}
if ($report.leanClrCliSha256 -cne $baseline.cliSha256 -or $report.leanClrCoreLibSha256 -cne $baseline.coreLibSha256) {
    throw 'The LeanCLR executable or CoreLib differs from the pinned baseline.'
}
if ($WindRunner) {
    $WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path
    $report.windVmSha256 = Get-ReplayDigest (Join-Path (Split-Path -Parent $WindRunner) 'WindEngine.Mod.DotNet.dll')
}

$layouts = Get-Content -Raw (Join-Path $PSScriptRoot 'layouts.json') | ConvertFrom-Json -AsHashtable
$failed = [Collections.Generic.List[string]]::new()
function Invoke-DateCase([string]$Program, [string[]]$Arguments, [string]$Log, [string[]]$Expected) {
    $path = Join-Path $out $Log
    $run = Invoke-ReplayProcess $Program $Arguments $out $path
    $matched = $run.exit -eq 0 -and !$run.errorText -and ($run.lines -join "`n") -ceq ($Expected -join "`n")
    if (!$matched) { $failed.Add($Log) }
    [ordered]@{ exit = $run.exit; matched = $matched; stdout = "$Log.stdout.log"; sha256 = Get-ReplayDigest "$path.stdout.log" }
}

foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $guestSdk "bin/DateTimeOffsets/release_$framework/DateTimeOffsets.dll"
    $runtime = if ($framework -eq 'net10.0') { '10.0.15' } else { '11.0.0' }
    $cases = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{ guestSha256 = Get-ReplayDigest $guest; desktopRuntime = $runtime; cases = $cases }
    foreach ($case in 'SemanticAliasing', 'DefaultLayout') {
        $label = "$framework.$case"
        $row = $cases[$case] = [ordered]@{}
        $expectedX64 = if ($case -eq 'DefaultLayout') { $layouts.desktopX64 } else { 'pass:SemanticAliasing' }
        $expectedX86 = if ($case -eq 'DefaultLayout') { $layouts.desktopX86 } else { 'pass:SemanticAliasing' }
        $row.desktopX64 = Invoke-DateCase $dotnet @('--fx-version', $runtime, $guest, $case) "$label.desktop-x64" $expectedX64
        $row.desktopX86 = Invoke-DateCase $DotnetX86 @('--fx-version', $runtime, $guest, $case) "$label.desktop-x86" $expectedX86
        if ($WindRunner) {
            $arguments = @('--fx-version', '10.0.15', $WindRunner, $guest, 'DateTimeOffsets', $case, 'default')
            $row.windX64 = Invoke-DateCase $dotnet $arguments "$label.wind-x64" $expectedX64
            $row.windX86 = Invoke-DateCase $DotnetX86 $arguments "$label.wind-x86" $expectedX86
        }
        if ($framework -eq 'net10.0') {
            $expectedLean = if ($case -eq 'DefaultLayout') { $layouts.leanClr } else { 'pass:SemanticAliasing', 'ok!' }
            $row.leanClr = Invoke-DateCase $lean @('-l', (Split-Path -Parent $guest), '-l', $bcl, '-e', "DateTimeOffsets::$case", 'DateTimeOffsets') "$label.leanclr" $expectedLean
        }
    }
}

$reportPath = Join-Path $out 'comparison.json'
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding utf8
if ($failed.Count) { throw "DateTimeOffset fixtures differed in $($failed -join ', '). See $reportPath." }
Write-Output "DateTimeOffset semantic and layout checks matched. See $reportPath."
