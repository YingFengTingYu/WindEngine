param(
    [Parameter(Mandatory)][string] $Runner,
    [string] $OutputDirectory,
    [string] $FrozenRunner,
    [string] $LeanClrFixtureRoot
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-memory-views/arraydata/comparison' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$dotnet = (Get-Command dotnet).Source
$report = [ordered]@{
    runnerSha256 = Get-ReplayDigest (Join-Path (Split-Path $Runner) 'WindEngine.Mod.DotNet.dll')
    frameworks = [ordered]@{}
}
if ($FrozenRunner) {
    $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path
    $report.frozenRunnerSha256 = Get-ReplayDigest (Join-Path (Split-Path $FrozenRunner) 'WindEngine.Mod.DotNet.dll')
}
if ($LeanClrFixtureRoot) {
    $oracle = Get-Content (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') -Raw | ConvertFrom-Json
    $archives = (Resolve-Path (Join-Path $LeanClrFixtureRoot 'archives')).Path
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($oracle.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $report.leanclrSha256 = Get-ReplayDigest $lean
    $report.coreLibSha256 = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
    if ($report.leanclrSha256 -cne $oracle.cliSha256 -or $report.coreLibSha256 -cne $oracle.coreLibSha256) {
        throw 'The reference CLI and CoreLib must match the pinned upstream baseline.'
    }
}

$sdk = Join-Path $out 'sdk'
& $dotnet build (Join-Path $PSScriptRoot 'ArrayDataReferences.csproj') -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Array reference guest build failed.' }
$failures = [Collections.Generic.List[string]]::new()
foreach ($framework in 'net10.0', 'net11.0') {
    $dir = Join-Path $sdk "bin/ArrayDataReferences/release_$framework"
    $guest = Join-Path $dir 'ArrayDataReferences.dll'
    $cases = @(& $dotnet $Runner --selectors $guest ArrayDataCases)
    if ($LASTEXITCODE -or $cases.Count -eq 0) { throw "Could not enumerate $framework selectors." }
    $rows = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{ guestSha256 = Get-ReplayDigest $guest; cases = $rows }
    foreach ($case in $cases) {
        $logs = [IO.Directory]::CreateDirectory((Join-Path $out "$framework/$case")).FullName
        $desktop = Invoke-ReplayProcess $dotnet @($guest,$case) $logs "$logs/desktop"
        if ($desktop.exit -or $desktop.errorText -or !$desktop.lines[0]) { throw "Desktop failed $case. See $logs." }
        $rows[$case] = $row = [ordered]@{ desktop = $desktop.lines }
        $expected = $desktop.lines -join "`n"
        $wind = Invoke-ReplayProcess $dotnet @($Runner,$guest,'ArrayDataCases',$case,'default') $logs "$logs/wind"
        $row.windMatched = $wind.exit -eq 0 -and !$wind.errorText -and ($wind.lines -join "`n") -ceq $expected
        if (!$row.windMatched) { $failures.Add("$framework/$case Wind") }
        if ($LeanClrFixtureRoot -and $framework -eq 'net10.0') {
            $reference = Invoke-ReplayProcess $lean @('-l',$dir,'-l',$bcl,'-e',"ArrayDataCases::$case",'ArrayDataReferences') $logs "$logs/lean"
            $row.leanMatched = $reference.exit -eq 0 -and !$reference.errorText -and ($reference.lines -join "`n") -ceq "$expected`nok!"
            if (!$row.leanMatched) { $failures.Add("$framework/$case LeanCLR") }
        }
        if ($FrozenRunner) {
            $prior = Invoke-ReplayProcess $dotnet @($FrozenRunner,$guest,'ArrayDataCases',$case,'default') $logs "$logs/frozen"
            $row.frozenRejected = $prior.exit -ne 0 -and $prior.errorText -match 'unavailable framework call .*MemoryMarshal::'
            if (!$row.frozenRejected) { $failures.Add("$framework/$case frozen package") }
        }
    }
}
$report | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $out 'comparison.json') -Encoding utf8
if ($failures.Count) { throw "Array reference differences in $($failures -join ', '). See $out." }
Write-Output "Array data reference observations match for both frameworks. See $out."
