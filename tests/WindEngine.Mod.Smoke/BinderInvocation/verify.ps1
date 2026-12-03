param(
    [string]$OutputDirectory,
    [string]$BaselineDirectory
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/binder-invocation' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnet = (Get-Command dotnet).Source
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
foreach ($project in 'BinderInvocation.csproj', '../CoreClrOracle/WindRunner.csproj') {
    & $dotnet build (Join-Path $PSScriptRoot $project) @flags
    if ($LASTEXITCODE) { throw "Build failed for $project." }
}
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$report = [ordered]@{ windSha256 = Get-ReplayDigest (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll'); frameworks = [ordered]@{} }
if ($BaselineDirectory) {
    $root = (Resolve-Path -LiteralPath $BaselineDirectory).Path
    $oldRunner = Join-Path $root 'runner-sdk/bin/WindRunner/release/WindRunner.dll'
    $oldPlayer = Join-Path $root 'player/Hello.Mod.Game.exe'
    $report.baselineWindSha256 = Get-ReplayDigest (Join-Path (Split-Path $oldRunner) 'WindEngine.Mod.DotNet.dll')
    $report.baselinePlayerSha256 = Get-ReplayDigest $oldPlayer
}

$cases = [ordered]@{
    RewardRules = 'result=18'
    Construction = 'result=5'
    FieldsAndProperties = 'result=20'
    Failures = 'result=failures'
}
$failures = [Collections.Generic.List[string]]::new()
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/BinderInvocation/release_$framework/BinderInvocation.dll"
    $rows = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{ guestSha256 = Get-ReplayDigest $guest; cases = $rows }
    foreach ($case in $cases.Keys) {
        $logs = [IO.Directory]::CreateDirectory((Join-Path $out "comparison/$framework/$case")).FullName
        $desktop = Invoke-ReplayProcess $dotnet @($guest, $case) $logs (Join-Path $logs 'desktop')
        $wind = Invoke-ReplayProcess $dotnet @($runner, $guest, 'BinderInvocationCases', $case, 'default') $logs (Join-Path $logs 'source')
        $expected = $cases[$case]
        $row = $rows[$case] = [ordered]@{
            desktopExit = $desktop.exit
            windExit = $wind.exit
            expected = $expected
            matched = $desktop.exit -eq 0 -and $wind.exit -eq 0 -and
                ($desktop.lines -join "`n") -ceq $expected -and ($wind.lines -join "`n") -ceq $expected
        }
        if (!$row.matched) { $failures.Add("$framework $case desktop/source") }
        if ($BaselineDirectory) {
            Copy-Item -LiteralPath $guest -Destination (Join-Path $logs 'FrameworkMap.dll')
            [IO.File]::WriteAllLines((Join-Path $logs 'expected.txt'), [string[]]@($expected))
            & $dotnet $runner --emit-adapter $guest BinderInvocationCases $case (Join-Path $logs 'Adapter.dll')
            if ($LASTEXITCODE) { throw "Adapter generation failed for $framework $case." }
            $oldWind = Invoke-ReplayProcess $dotnet @($oldRunner, $guest, 'BinderInvocationCases', $case, 'default') $logs (Join-Path $logs 'baseline-managed')
            $oldNative = Invoke-ReplayProcess $oldPlayer @('--framework-map', $logs) (Split-Path $oldPlayer) (Join-Path $logs 'baseline-native')
            $row.baselineManagedExit = $oldWind.exit
            $row.baselineNativeExit = $oldNative.exit
            $row.baselineManagedError = ($oldWind.errorText -split '\r?\n' | Select-String 'VmFaultException' | Select-Object -First 1).Line
            $row.baselineNativeError = ($oldNative.errorText -split '\r?\n' | Select-String 'VmFaultException' | Select-Object -First 1).Line
        }
    }
}
$report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $out 'comparison.json') -Encoding utf8
if ($failures.Count) { throw "Binder invocation differences for $($failures -join ', '). See $out." }
Write-Host "Four Binder invocation entries match desktop CLR for both framework targets. See $out."
