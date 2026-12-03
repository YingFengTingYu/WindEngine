param(
    [string]$OutputDirectory,
    [string]$LeanClrFixtureRoot,
    [string]$WindRunner
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-memory-views/layout-oracle' }
if (!$LeanClrFixtureRoot) { $LeanClrFixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'guest-sdk'
$dotnet = (Get-Command dotnet).Source
$runtime = '10.0.15'
& $dotnet build (Join-Path $PSScriptRoot 'LayoutOracle.csproj') -c Release --artifacts-path $sdk --nologo -v:q -p:NuGetAudit=false
if ($LASTEXITCODE) { throw 'Layout oracle build failed.' }

$guest = Join-Path $sdk 'bin/LayoutOracle/release/LayoutOracle.dll'
$baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
$archives = Join-Path (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path 'archives'
$lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$report = [ordered]@{
    dotnetRuntime = $runtime
    sourceSha256 = Get-ReplayDigest (Join-Path $PSScriptRoot 'LayoutOracle.cs')
    guestSha256 = Get-ReplayDigest $guest
    leanClrRevision = $baseline.revision
    leanClrCliSha256 = Get-ReplayDigest $lean
    leanClrCoreLibSha256 = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
    cases = [ordered]@{}
}
if ($report.leanClrCliSha256 -cne $baseline.cliSha256 -or $report.leanClrCoreLibSha256 -cne $baseline.coreLibSha256) {
    throw 'The LeanCLR executable or CoreLib differs from the pinned baseline.'
}
if ($WindRunner) {
    $WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path
    $report.windVmSha256 = Get-ReplayDigest (Join-Path (Split-Path -Parent $WindRunner) 'WindEngine.Mod.DotNet.dll')
}

function Invoke-LayoutCase([string]$Program, [string[]]$Arguments, [string]$Label, [string[]]$Expected) {
    $log = Join-Path $out $Label
    $run = Invoke-ReplayProcess $Program $Arguments $out $log
    [ordered]@{
        exit = $run.exit
        matched = $run.exit -eq 0 -and !$run.errorText -and ($run.lines -join "`n") -ceq ($Expected -join "`n")
        stdout = "$Label.stdout.log"
        sha256 = Get-ReplayDigest "$log.stdout.log"
    }
}

$failed = [Collections.Generic.List[string]]::new()
foreach ($case in 'Observe', 'FixedValues', 'DecimalRaw') {
    $desktopExpected = if ($case -eq 'Observe') { Get-Content (Join-Path $PSScriptRoot 'desktop.txt') } else { "pass:$case" }
    $leanExpected = if ($case -eq 'Observe') { Get-Content (Join-Path $PSScriptRoot 'leanclr.txt') } else { "pass:$case", 'ok!' }
    $row = $report.cases[$case] = [ordered]@{
        desktop = Invoke-LayoutCase $dotnet @('--fx-version', $runtime, $guest, $case) "$case.desktop" $desktopExpected
        leanClr = Invoke-LayoutCase $lean @('-l', (Split-Path -Parent $guest), '-l', $bcl, '-e', "LayoutOracle::$case", 'LayoutOracle') "$case.leanclr" $leanExpected
    }
    if ($WindRunner) {
        $row.wind = Invoke-LayoutCase $dotnet @($WindRunner, $guest, 'LayoutOracle', $case, 'default') "$case.wind" $desktopExpected
    }
    foreach ($engine in $row.Keys) {
        if (!$row[$engine].matched) { $failed.Add("$case $engine") }
    }
}

$reportPath = Join-Path $out 'comparison.json'
$report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $reportPath -Encoding utf8
if ($failed.Count) { throw "Unexpected layout oracle results for $($failed -join ', '). See $reportPath." }
Write-Output "Layout oracle outcomes matched. See $reportPath."
