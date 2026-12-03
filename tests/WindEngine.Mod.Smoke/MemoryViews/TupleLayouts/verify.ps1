[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [string]$WindRunner,
    [string]$FrozenRunner,
    [string]$FrozenPackageManifest,
    [string]$FrozenPackageDirectory,
    [string]$LeanClrFixtureRoot,
    [string]$DotnetX86 = (Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe'),
    [string]$RuntimeNet10 = '10.0.15',
    [string]$RuntimeNet11 = '11.0.0',
    [switch]$ReferenceOnly
)

$ErrorActionPreference = 'Stop'
if ($WindRunner -and $ReferenceOnly) { throw 'Supply either -WindRunner or -ReferenceOnly.' }
. (Join-Path $PSScriptRoot '../../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$oracle = Join-Path $PSScriptRoot '../../CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-tuple-layouts' }
if (!$FrozenPackageManifest) { $FrozenPackageManifest = Join-Path $repo 'artifacts/mod-channels/package.json' }
if (!$FrozenPackageDirectory) { $FrozenPackageDirectory = Join-Path $repo 'artifacts/packages' }
if (!$LeanClrFixtureRoot) { $LeanClrFixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnetX64 = (Get-Command dotnet).Source
$DotnetX86 = (Resolve-Path -LiteralPath $DotnetX86).Path
$FrozenPackageDirectory = (Resolve-Path -LiteralPath $FrozenPackageDirectory).Path
$flags = @('-c', 'Release', '--nologo', '-v:q', '-p:NuGetAudit=false')

$hosts = [ordered]@{ x64 = $dotnetX64; x86 = $DotnetX86 }
$runtimeVersions = [ordered]@{ 'net10.0' = $RuntimeNet10; 'net11.0' = $RuntimeNet11 }
$desktopCoreLibs = [ordered]@{}
foreach ($architecture in $hosts.Keys) {
    $hostPath = $hosts[$architecture]
    $info = & $hostPath --info
    if ($LASTEXITCODE -or !(($info -join "`n") -match "Architecture:\s+$architecture")) {
        throw "Expected a desktop CLR $architecture host at $hostPath."
    }
    $desktopCoreLibs[$architecture] = [ordered]@{}
    $runtimes = & $hostPath --list-runtimes
    foreach ($framework in $runtimeVersions.Keys) {
        $runtime = $runtimeVersions[$framework]
        $line = $runtimes | Where-Object { $_ -like "Microsoft.NETCore.App $runtime *" } | Select-Object -First 1
        if ($line -notmatch '\[(.+)\]$') { throw "Missing Microsoft.NETCore.App $runtime for $architecture." }
        $desktopCoreLibs[$architecture][$framework] = Get-ReplayDigest (Join-Path $Matches[1] "$runtime/System.Private.CoreLib.dll")
    }
}

$baseline = Get-Content -LiteralPath (Join-Path $oracle 'upstream-baseline.json') -Raw | ConvertFrom-Json
$archives = Join-Path (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path 'archives'
$lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$leanCliHash = Get-ReplayDigest $lean
$leanCoreLibHash = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
if ($leanCliHash -cne $baseline.cliSha256 -or $leanCoreLibHash -cne $baseline.coreLibSha256) {
    throw 'The LeanCLR executable or CoreLib differs from the recorded upstream baseline.'
}

$packageManifest = Get-Content -LiteralPath $FrozenPackageManifest -Raw | ConvertFrom-Json
$packageRecords = [ordered]@{}
foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.DotNet') {
    $package = @($packageManifest.packages | Where-Object id -CEQ $id)
    if ($package.Count -ne 1) { throw "Expected one $id entry in $FrozenPackageManifest." }
    $file = Join-Path $FrozenPackageDirectory $package[0].file
    $hash = Get-ReplayDigest $file
    if ($hash -cne $package[0].sha256) { throw "$file differs from the frozen package manifest." }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $entry = $zip.GetEntry("lib/net10.0/$id.dll")
        if (!$entry) { throw "$file does not contain lib/net10.0/$id.dll." }
        $stream = $entry.Open()
        try { $payloadHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
    }
    finally { $zip.Dispose() }
    $packageRecords[$id] = [ordered]@{ file = $package[0].file; sha256 = $hash; payloadSha256 = $payloadHash }
}

$guestSdk = Join-Path $out 'guest-sdk'
& $dotnetX64 build (Join-Path $PSScriptRoot 'TupleLayouts.csproj') --artifacts-path $guestSdk @flags
if ($LASTEXITCODE) { throw 'ValueTuple guest build failed.' }

$runnerProject = Join-Path $oracle 'WindRunner.csproj'
if (!$FrozenRunner) {
    $frozenSdk = Join-Path $out 'frozen-sdk'
    & $dotnetX64 build $runnerProject --artifacts-path $frozenSdk @flags `
        "-p:ModPackageVersion=$($packageManifest.version)" "-p:RestoreAdditionalProjectSources=$FrozenPackageDirectory"
    if ($LASTEXITCODE) { throw 'Frozen Wind runner build failed.' }
    $FrozenRunner = Join-Path $frozenSdk 'bin/WindRunner/release/WindRunner.dll'
}
$FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path
foreach ($id in $packageRecords.Keys) {
    $runnerPayload = Join-Path (Split-Path -Parent $FrozenRunner) "$id.dll"
    if ((Get-ReplayDigest $runnerPayload) -cne $packageRecords[$id].payloadSha256) {
        throw "$runnerPayload differs from the frozen package payload."
    }
}
if (!$WindRunner -and !$ReferenceOnly) {
    $runnerSdk = Join-Path $out 'runner-sdk'
    & $dotnetX64 build $runnerProject --artifacts-path $runnerSdk @flags
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $WindRunner = Join-Path $runnerSdk 'bin/WindRunner/release/WindRunner.dll'
}
if ($WindRunner) { $WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path }

$report = [ordered]@{
    sourceSha256 = Get-ReplayDigest (Join-Path $PSScriptRoot 'TupleLayouts.cs')
    layoutsSha256 = Get-ReplayDigest (Join-Path $PSScriptRoot 'layouts.json')
    desktopCoreLibs = $desktopCoreLibs
    leanClr = [ordered]@{
        revision = $baseline.revision
        coreLibVersion = $baseline.bclVersion
        cliSha256 = $leanCliHash
        coreLibSha256 = $leanCoreLibHash
    }
    frozen = [ordered]@{
        version = $packageManifest.version
        manifestSha256 = Get-ReplayDigest $FrozenPackageManifest
        runnerSha256 = Get-ReplayDigest $FrozenRunner
        packages = $packageRecords
    }
    frameworks = [ordered]@{}
}
if ($WindRunner) {
    $report.wind = [ordered]@{
        runnerSha256 = Get-ReplayDigest $WindRunner
        backendSha256 = Get-ReplayDigest (Join-Path (Split-Path -Parent $WindRunner) 'WindEngine.Mod.DotNet.dll')
    }
}

$layouts = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'layouts.json') -Raw | ConvertFrom-Json -AsHashtable
$cases = @('Arities', 'ScalarKinds', 'NestedRest', 'MixedAliasing', 'NestedAliasing', 'CrossElementAliasing',
    'ReferenceRejection', 'AfterCollection')
$failed = [Collections.Generic.List[string]]::new()
$replayCases = [ordered]@{ x64 = [Collections.Generic.List[object]]::new(); x86 = [Collections.Generic.List[object]]::new() }

function Invoke-TupleCase([string]$Program, [string[]]$Arguments, [string]$Label, [string[]]$Expected, [string]$ExpectedFault) {
    $log = Join-Path $out $Label
    $run = Invoke-ReplayProcess $Program $Arguments $out $log
    $matchesClr = $run.exit -eq 0 -and !$run.errorText -and ($run.lines -join "`n") -ceq ($Expected -join "`n")
    $matched = if ($ExpectedFault) {
        $run.exit -ne 0 -and ($run.errorText -cmatch $ExpectedFault)
    } else { $matchesClr }
    if (!$matched) { $failed.Add($Label) }
    [ordered]@{
        exit = $run.exit
        matched = $matched
        expected = if ($ExpectedFault) { $ExpectedFault } else { $Expected }
        stdout = "$Label.stdout.log"
        stdoutSha256 = Get-ReplayDigest "$log.stdout.log"
        stdoutLines = @($run.lines | Where-Object { $_ })
        stderr = "$Label.stderr.log"
        stderrSha256 = Get-ReplayDigest "$log.stderr.log"
    }
}

foreach ($framework in $runtimeVersions.Keys) {
    $guest = Join-Path $guestSdk "bin/TupleLayouts/release_$framework/TupleLayouts.dll"
    $matrix = [ordered]@{}
    $report.frameworks[$framework] = [ordered]@{
        guestSha256 = Get-ReplayDigest $guest
        desktopRuntime = $runtimeVersions[$framework]
        cases = $matrix
    }
    foreach ($case in $cases) {
        $label = "$framework.$case"
        $profile = if ($case -eq 'AfterCollection') { 'gc' } else { 'default' }
        $results = $matrix[$case] = [ordered]@{ profile = $profile }
        $leanExpected = if ($layouts.Contains($case)) { $layouts[$case].leanClr } else { "pass:$case" }
        $results.leanClr = Invoke-TupleCase $lean @('-l', (Split-Path -Parent $guest), '-l', $bcl, '-e',
            "TupleLayouts::$case", 'TupleLayouts') "$label.leanclr" (@($leanExpected) + 'ok!')
        foreach ($architecture in $hosts.Keys) {
            $engine = "desktop$($architecture.ToUpperInvariant())"
            $expected = if ($layouts.Contains($case)) { $layouts[$case][$engine] } else { "pass:$case" }
            $desktop = $results[$engine] = Invoke-TupleCase $hosts[$architecture] `
                @('--fx-version', $runtimeVersions[$framework], $guest, $case) "$label.desktop-$architecture" $expected
            $fault = if ($case -ne 'ReferenceRejection') { "VmFaultException: No managed storage layout for 'System\.ValueTuple" }
            $results["frozen$($architecture.ToUpperInvariant())"] = Invoke-TupleCase $hosts[$architecture] `
                @('--fx-version', $RuntimeNet10, $FrozenRunner, $guest, 'TupleLayouts', $case, $profile) `
                "$label.frozen-$architecture" $expected $fault
            if ($WindRunner) {
                $results["wind$($architecture.ToUpperInvariant())"] = Invoke-TupleCase $hosts[$architecture] `
                    @('--fx-version', $RuntimeNet10, $WindRunner, $guest, 'TupleLayouts', $case, $profile) `
                    "$label.wind-$architecture" $expected
            }
            if ($desktop.matched) {
                $replayCases[$architecture].Add(@{
                    name = "TupleLayouts-$framework/$case"; framework = $framework; guestPath = $guest
                    selector = $case; profile = $profile; expectedPath = Join-Path $out $desktop.stdout
                })
            }
        }
    }
}

$reportPath = Join-Path $out 'comparison.json'
$report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $reportPath -Encoding utf8

function Stage-Player([string]$Architecture, [object[]]$Cases) {
    $directory = [IO.Directory]::CreateDirectory((Join-Path $out "player-$Architecture")).FullName
    $manifest = [ordered]@{ desktopArchitecture = $Architecture; cases = @() }
    $rows = foreach ($case in $Cases) {
        $suite = Split-Path -Parent $case.name
        $folder = [IO.Directory]::CreateDirectory((Join-Path $directory $suite)).FullName
        $guest = "$suite/TupleLayouts.dll"
        $adapter = "$suite/$($case.selector).adapter.dll"
        $expected = "$suite/$($case.selector).stdout.log"
        Copy-Item -LiteralPath $case.guestPath -Destination $folder
        Copy-Item -LiteralPath $case.expectedPath -Destination (Join-Path $directory $expected)
        & $dotnetX64 --fx-version $RuntimeNet10 $FrozenRunner --emit-adapter $case.guestPath TupleLayouts $case.selector (Join-Path $directory $adapter)
        if ($LASTEXITCODE) { throw "Could not emit an adapter for $($case.name)." }
        $manifest.cases += [ordered]@{
            name = $case.name
            targetFramework = $case.framework
            desktopRuntime = $runtimeVersions[$case.framework]
            profile = $case.profile
            guest = @{ file = $guest; sha256 = Get-ReplayDigest (Join-Path $directory $guest) }
            adapter = @{ file = $adapter; sha256 = Get-ReplayDigest (Join-Path $directory $adapter) }
            expected = @{ file = $expected; sha256 = Get-ReplayDigest (Join-Path $directory $expected) }
        }
        "$($case.name)`t$guest`t$adapter`t$($case.profile)`t$expected"
    }
    $rows | Set-Content -LiteralPath (Join-Path $directory 'cases.tsv') -Encoding utf8
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $directory 'manifest.json') -Encoding utf8
}

foreach ($architecture in $hosts.Keys) {
    if ($replayCases[$architecture].Count -eq $cases.Count * $runtimeVersions.Count) {
        Stage-Player $architecture $replayCases[$architecture].ToArray()
    }
}
if ($failed.Count) { throw "ValueTuple cases differed in $($failed -join ', '). See $reportPath." }
Write-Output "ValueTuple layouts and aliasing matched the reference expectations. See $reportPath."
