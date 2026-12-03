param(
    [string]$OutputDirectory,
    [string]$FixedSdkDirectory,
    [string]$LeanClrFixtureRoot
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/range-slices' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnet = (Get-Command dotnet).Source
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
& $dotnet build (Join-Path $PSScriptRoot 'RangeSlices.csproj') @flags
if ($LASTEXITCODE) { throw 'Range slice guest build failed.' }
& $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$report = [ordered]@{ windSha256 = Get-ReplayDigest (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll') }

if ($FixedSdkDirectory) {
    $fixedSdk = (Resolve-Path -LiteralPath $FixedSdkDirectory).Path
    $player = Join-Path $fixedSdk 'player/Hello.Mod.Game.exe'
    $fixedRunner = Join-Path $fixedSdk 'assembly-tests/sdk/bin/WindRunner/release/WindRunner.dll'
    $report.fixedPlayerSha256 = Get-ReplayDigest $player
    $report.fixedWindSha256 = Get-ReplayDigest (Join-Path (Split-Path $fixedRunner) 'WindEngine.Mod.DotNet.dll')
}
if ($LeanClrFixtureRoot) {
    $root = (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path
    $baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
    $lean = Join-Path $root 'archives/coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $root "archives/leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $corelib = Join-Path $bcl 'System.Private.CoreLib.dll'
    $report.leanClrRevision = $baseline.revision
    $report.leanClrSha256 = Get-ReplayDigest $lean
    $report.leanClrCoreLibSha256 = Get-ReplayDigest $corelib
    if ($report.leanClrSha256 -cne $baseline.cliSha256 -or $report.leanClrCoreLibSha256 -cne $baseline.coreLibSha256) {
        throw 'The cached LeanCLR executable or CoreLib differs from the pinned baseline.'
    }
}

$expected = [ordered]@{
    Slicing = 'result=slicing'
    Covariance = 'result=covariance'
    StructCopies = 'result=struct copies'
    IndexAndRange = 'result=index and range'
    Activations = 'result=activations'
    Validation = 'result=validation'
}
$leanDifferences = @{
    Covariance = 'System.InvalidCastException'
    Activations = 'System.ArgumentException'
}

$failures = [Collections.Generic.List[string]]::new()
$report.frameworks = [ordered]@{}
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/RangeSlices/release_$framework/RangeSlices.dll"
    $rows = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{ guestSha256 = Get-ReplayDigest $guest; cases = $rows }
    foreach ($case in $expected.Keys) {
        $logs = [IO.Directory]::CreateDirectory((Join-Path $out "comparison/$framework/$case")).FullName
        $desktop = Invoke-ReplayProcess $dotnet @($guest, $case) $logs (Join-Path $logs 'desktop')
        $wind = Invoke-ReplayProcess $dotnet @($runner, $guest, 'SliceCases', $case, 'default') $logs (Join-Path $logs 'source')
        $expectedLine = $expected[$case]
        $row = $rows[$case] = [ordered]@{
            desktopExit = $desktop.exit
            windExit = $wind.exit
            expected = $expectedLine
            matched = $desktop.exit -eq 0 -and $wind.exit -eq 0 -and
                ($desktop.lines -join "`n") -ceq $expectedLine -and ($wind.lines -join "`n") -ceq $expectedLine
        }
        if (!$row.matched) { $failures.Add("$framework $case desktop/source") }

        if ($LeanClrFixtureRoot -and $framework -eq 'net10.0') {
            $original = Invoke-ReplayProcess $lean @('-l', (Split-Path $guest), '-l', $bcl, '-e', "SliceCases::$case", 'RangeSlices') $logs (Join-Path $logs 'leanclr')
            $row.leanClrExit = $original.exit
            $row.leanClrMatched = $original.exit -eq 0 -and ($original.lines -join "`n") -ceq "$expectedLine`nok!"
            if ($leanDifferences.ContainsKey($case)) {
                $row.expectedLeanClrException = $leanDifferences[$case]
                if ($original.exit -eq 0 -or ($original.errorText.Trim() -split '\r?\n')[-1] -cne $row.expectedLeanClrException) {
                    $failures.Add("$framework $case LeanCLR difference")
                }
            } elseif (!$row.leanClrMatched) { $failures.Add("$framework $case LeanCLR") }
        }

        if ($FixedSdkDirectory) {
            Copy-Item -LiteralPath $guest -Destination (Join-Path $logs 'FrameworkMap.dll')
            [IO.File]::WriteAllLines((Join-Path $logs 'expected.txt'), [string[]]@($expectedLine))
            & $dotnet $runner --emit-adapter $guest SliceCases $case (Join-Path $logs 'Adapter.dll')
            if ($LASTEXITCODE) { throw "Adapter generation failed for $framework $case." }
            $fixedWind = Invoke-ReplayProcess $dotnet @($fixedRunner, $guest, 'SliceCases', $case, 'default') $logs (Join-Path $logs 'fixed-managed')
            $fixedPlayer = Invoke-ReplayProcess $player @('--framework-map', $logs) (Split-Path $player) (Join-Path $logs 'fixed-native')
            $row.fixedWindExit = $fixedWind.exit
            $row.fixedPlayerExit = $fixedPlayer.exit
            $row.fixedWindFailure = ($fixedWind.errorText -split '\r?\n' | Select-String 'WindEngine.Mod.DotNet.VmFaultException' | Select-Object -First 1).Line
            $row.fixedPlayerFailure = ($fixedPlayer.errorText -split '\r?\n' | Select-String 'WindEngine.Mod.DotNet.VmFaultException' | Select-Object -First 1).Line
            if ($fixedWind.exit -eq 0 -or $fixedPlayer.exit -eq 0 -or
                $row.fixedWindFailure -notmatch 'System\.(Index|Range)' -or $row.fixedPlayerFailure -notmatch 'System\.(Index|Range)') {
                $failures.Add("$framework $case fixed SDK")
            }
        }
    }
}

$report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $out 'comparison.json') -Encoding utf8
if ($failures.Count) { throw "Range slice differences: $($failures -join ', '). See $out." }
Write-Host "Six range slice entries match desktop CLR for both framework targets. See $out."
