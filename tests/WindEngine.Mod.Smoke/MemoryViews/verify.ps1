param(
    [string]$OutputDirectory,
    [string]$WindRunner,
    [string]$GuestArtifactsDirectory,
    [string]$FrozenRunner,
    [string]$LeanClrFixtureRoot,
    [switch]$ReferenceOnly
)

$ErrorActionPreference = 'Stop'
if ($WindRunner -and $ReferenceOnly) { throw 'Supply either -WindRunner or -ReferenceOnly.' }
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-memory-views/contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnet = (Get-Command dotnet).Source
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '-p:NuGetAudit=false')
if ($GuestArtifactsDirectory) {
    $guestSdk = (Resolve-Path -LiteralPath $GuestArtifactsDirectory).Path
} else {
    $guestSdk = Join-Path $out 'guest-sdk'
    & $dotnet build (Join-Path $PSScriptRoot 'MemoryViews.csproj') --artifacts-path $guestSdk @flags
    if ($LASTEXITCODE) { throw 'Memory views guest build failed.' }
}

if (!$WindRunner -and !$ReferenceOnly) {
    $runnerSdk = Join-Path $out 'runner-sdk'
    & $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $runnerSdk @flags
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $WindRunner = Join-Path $runnerSdk 'bin/WindRunner/release/WindRunner.dll'
}

$report = [ordered]@{
    dotnetHost = $dotnet
    dotnetRuntimes = @(& $dotnet --list-runtimes | Where-Object { $_ -like 'Microsoft.NETCore.App *' })
    frameworks = [ordered]@{}
}
if ($WindRunner) {
    $WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path
    $report.windVmSha256 = Get-ReplayDigest (Join-Path (Split-Path $WindRunner) 'WindEngine.Mod.DotNet.dll')
}
if ($FrozenRunner) {
    $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path
    $report.frozenVmSha256 = Get-ReplayDigest (Join-Path (Split-Path $FrozenRunner) 'WindEngine.Mod.DotNet.dll')
    if ($report.frozenVmSha256 -cne 'F5080D12DFBBE7A163E1AA493715B6F89B915B9E16CB0F52B4CCC368BDF9D8B2') {
        throw 'The frozen Wind backend differs from the Binder baseline.'
    }
}
if ($LeanClrFixtureRoot) {
    $archives = Join-Path (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path 'archives'
    $baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $report.leanClrRevision = $baseline.revision
    $report.leanClrCoreLibVersion = $baseline.bclVersion
    $report.leanClrCliSha256 = Get-ReplayDigest $lean
    $report.leanClrCoreLibSha256 = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
    if ($report.leanClrCliSha256 -cne $baseline.cliSha256 -or $report.leanClrCoreLibSha256 -cne $baseline.coreLibSha256) {
        throw 'The LeanCLR executable or CoreLib differs from the pinned baseline.'
    }
}

$cases = @(
    'CastWritable', 'CastReadOnly', 'CastNested', 'CastPaddedStruct', 'CastRejectsReferences', 'CastTupleFieldAliases', 'CastNullableTupleFields',
    'CastStackAndEmpty', 'CastAfterCollection', 'CastGuid', 'CastDateTime', 'CastTimeSpan',
    'ArrayBackedIntegers', 'ArrayBackedReferences',
    'ArrayBackedStructs', 'CovariantArrays', 'PrimitiveArrayAliases', 'StringBackedCharacters', 'MemoryRanges', 'MemoryDefaults',
    'MemoryBounds', 'MemoryCopy', 'MemoryEquality', 'MemoryAfterCollection', 'MemoryAfterAwait',
    'ByteMemoryControl', 'ByteSpanControl'
)

function Invoke-MemoryCase([string]$Program, [string[]]$Arguments, [string]$Directory, [string]$Runtime, [string]$Expected) {
    $log = Join-Path $Directory $Runtime
    try {
        $run = Invoke-ReplayProcess $Program $Arguments $Directory $log
        $errors = @($run.errorText -split '\r?\n' | Where-Object { $_ })
        $vmError = $errors | Where-Object { $_ -match 'WindEngine\.Mod\.DotNet\.Vm(?:Fault|Limit)Exception:' } | Select-Object -First 1
        [ordered]@{
            exit = $run.exit
            matched = $run.exit -eq 0 -and !$run.errorText -and ($run.lines -join "`n") -ceq $Expected
            diagnostic = if ($vmError) { $vmError.Trim() } elseif ($Runtime -eq 'leanclr') { $errors[-1] } else { $errors[0] }
        }
    }
    catch {
        [ordered]@{ exit = $null; matched = $false; diagnostic = $_.Exception.Message }
    }
}

$failures = [Collections.Generic.List[string]]::new()
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $guestSdk "bin/MemoryViews/release_$framework/MemoryViews.dll"
    $rows = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{ guestSha256 = Get-ReplayDigest $guest; cases = $rows }
    foreach ($case in $cases) {
        $logs = [IO.Directory]::CreateDirectory((Join-Path $out "comparison/$framework/$case")).FullName
        $expected = "pass:$case"
        $mode = if ($case.EndsWith('AfterCollection')) { 'gc' } else { 'default' }
        $row = $rows[$case] = [ordered]@{
            expected = $expected
            desktop = Invoke-MemoryCase $dotnet @($guest, $case) $logs 'desktop' $expected
        }
        if (!$row.desktop.matched) { $failures.Add("$framework $case desktop") }

        if ($WindRunner) {
            $row.wind = Invoke-MemoryCase $dotnet @($WindRunner, $guest, 'MemoryViews', $case, $mode) $logs 'wind' $expected
            if (!$row.wind.matched) { $failures.Add("$framework $case Wind") }
        }
        if ($LeanClrFixtureRoot -and $framework -eq 'net10.0') {
            $row.leanClr = Invoke-MemoryCase $lean @('-l', (Split-Path $guest), '-l', $bcl, '-e', "MemoryViews::$case", 'MemoryViews') $logs 'leanclr' "$expected`nok!"
            $row.leanClr.baselineMatched = if ($case -eq 'PrimitiveArrayAliases') {
                $row.leanClr.expectedException = 'System.InvalidCastException'
                $null -ne $row.leanClr.exit -and $row.leanClr.exit -ne 0 -and $row.leanClr.diagnostic -ceq $row.leanClr.expectedException
            } else {
                $row.leanClr.matched
            }
            if (!$row.leanClr.baselineMatched) { $failures.Add("$framework $case LeanCLR") }
        }
        if ($FrozenRunner) {
            $row.frozen = Invoke-MemoryCase $dotnet @($FrozenRunner, $guest, 'MemoryViews', $case, $mode) $logs 'frozen' $expected
            $row.frozen.expected = if ($case -eq 'ByteSpanControl') { 'pass' } else { 'memory API fault' }
            $row.frozen.baselineMatched = if ($case -eq 'ByteSpanControl') {
                $row.frozen.matched
            } else {
                $pattern = if ($case.StartsWith('Cast')) { 'unavailable framework call .*MemoryMarshal::Cast' }
                else { '(Unsupported mod call|Cannot construct) .*System\.(ReadOnlyMemory|Memory)' }
                $null -ne $row.frozen.exit -and $row.frozen.exit -ne 0 -and
                    $row.frozen.diagnostic -match "VmFaultException: .*$pattern"
            }
            if (!$row.frozen.baselineMatched) { $failures.Add("$framework $case frozen Wind") }
        }
    }
}

$reportPath = Join-Path $out 'comparison.json'
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding utf8
if ($failures.Count) { throw "Memory views differed in $($failures -join ', '). See $reportPath." }
Write-Output "$($cases.Count) memory view cases per framework met the expected outcomes. See $reportPath."
