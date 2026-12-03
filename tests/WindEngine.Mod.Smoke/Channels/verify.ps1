#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$FixtureRoot,
    [switch]$BaselineOnly
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-channels/contracts' }
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$dotnet = (Get-Command dotnet).Source
$expected = Get-Content "$PSScriptRoot/expected.json" -Raw | ConvertFrom-Json -AsHashtable
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
$upstream = Get-Content "$oracle/upstream-baseline.json" -Raw | ConvertFrom-Json -AsHashtable
$baseline = Get-Content "$PSScriptRoot/baseline.json" -Raw | ConvertFrom-Json -AsHashtable
$versions = [ordered]@{'net10.0' = '10.0.15'; 'net11.0' = '11.0.0'}
$failures = [Collections.Generic.List[string]]::new()
$report = [ordered]@{
    sdk = (& $dotnet --version).Trim()
    desktopRuntime = $versions
    desktopChannelsSha256 = [ordered]@{}
    guests = [ordered]@{}
    wind = [ordered]@{}
    lean = [ordered]@{revision = $upstream.revision}
    cases = [ordered]@{}
}
foreach ($runtime in (& $dotnet --list-runtimes)) {
    if ($runtime -cmatch '^Microsoft\.NETCore\.App (\S+) \[(.+)\]$' -and $versions.Values -ccontains $Matches[1]) {
        $channels = Join-Path $Matches[2] "$($Matches[1])/System.Threading.Channels.dll"
        $report.desktopChannelsSha256[$Matches[1]] = Get-ReplayDigest $channels
    }
}

function Invoke-Observation([string]$Label, [string]$Program, [string[]]$Arguments, [string[]]$ExpectedLines) {
    $log = Join-Path $out $Label
    $exit = $null
    $problem = $null
    try {
        $run = Invoke-ReplayProcess $Program $Arguments $out $log
        $exit = $run.exit
    }
    catch {
        $problem = $_.Exception.Message
    }
    $stdout = if (Test-Path -LiteralPath "$log.stdout.log") { [IO.File]::ReadAllText("$log.stdout.log") }
    $stderr = if (Test-Path -LiteralPath "$log.stderr.log") { [IO.File]::ReadAllText("$log.stderr.log") }
    $expectedText = ($ExpectedLines -join "`n") + "`n"
    [ordered]@{
        exit = $exit
        exitHex = if ($null -ne $exit) { '{0:X8}' -f $exit }
        matchedDesktop = !$problem -and $exit -eq 0 -and $stdout.ReplaceLineEndings("`n") -ceq $expectedText -and !$stderr
        stdout = $stdout
        stderrLength = if ($null -ne $stderr) { $stderr.Length }
        diagnostic = ($stderr -split '\r?\n' | Where-Object { $_ } | Select-Object -First 1)
        processError = $problem
        stdoutLog = "$Label.stdout.log"
        stderrLog = "$Label.stderr.log"
    }
}

function Build-Project([string]$Project, [string]$Sdk, [string]$Label, [string[]]$Properties = @()) {
    $log = Join-Path $out "$Label.build.log"
    $build = @('build', $Project, '-c', 'Release', '--nologo', '-v:q', '--artifacts-path', $Sdk)
    & $dotnet @build @Properties *> $log
    if ($LASTEXITCODE) {
        $failures.Add("$Label build failed. See $log.")
        return $false
    }
    return $true
}

function Confirm-Hash([string]$File, [string]$Sha256) {
    if (!(Test-Path -LiteralPath $File)) {
        $failures.Add("Missing pinned input $File.")
        return $false
    }
    if ((Get-ReplayDigest $File) -cne $Sha256) {
        $failures.Add("Unexpected SHA256 for $File.")
        return $false
    }
    return $true
}

$guestSdk = Join-Path $out 'sdk'
$guestBuilt = Build-Project "$PSScriptRoot/ChannelReplay.csproj" $guestSdk 'guest'
$runners = [ordered]@{}
$frozenVersion = $baseline.windVersion
$frozen = Join-Path $repo "artifacts/packages/WindEngine.Mod.DotNet.$frozenVersion.nupkg"
if (Confirm-Hash $frozen $baseline.windPackageSha256) {
    $sdk = Join-Path $out 'frozen-sdk'
    if (Build-Project "$oracle/WindRunner.csproj" $sdk 'frozen-wind' @("-p:ModPackageVersion=$frozenVersion")) {
        $bin = Join-Path $sdk 'bin/WindRunner/release'
        if (Confirm-Hash "$bin/WindEngine.Mod.DotNet.dll" $baseline.windBackendSha256) {
            $runners.frozen = Join-Path $bin 'WindRunner.dll'
            $report.wind.frozen = [ordered]@{
                packageVersion = $frozenVersion
                packageSha256 = $baseline.windPackageSha256
                backendSha256 = $baseline.windBackendSha256
            }
        }
    }
}
if (!$BaselineOnly) {
    $sdk = Join-Path $out 'source-sdk'
    if (Build-Project "$oracle/WindRunner.csproj" $sdk 'source-wind') {
        $bin = Join-Path $sdk 'bin/WindRunner/release'
        $runners.source = Join-Path $bin 'WindRunner.dll'
        $report.wind.source = [ordered]@{backendSha256 = Get-ReplayDigest "$bin/WindEngine.Mod.DotNet.dll"}
    }
}

$archives = Join-Path $FixtureRoot 'archives'
$lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archives "leanclr-$($upstream.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$corelib = Join-Path $bcl 'System.Private.CoreLib.dll'
$channels = Join-Path $bcl 'System.Threading.Channels.dll'
$pinnedLean = @(
    Confirm-Hash $lean $upstream.cliSha256
    Confirm-Hash $corelib $upstream.coreLibSha256
    Confirm-Hash $channels $baseline.leanChannelsSha256
) -notcontains $false
if ($pinnedLean) {
    $report.lean.cliSha256 = Get-ReplayDigest $lean
    $report.lean.coreLibSha256 = Get-ReplayDigest $corelib
    $report.lean.channelsSha256 = Get-ReplayDigest $channels
}

if ($guestBuilt) {
    foreach ($framework in $versions.Keys) {
        $guest = Join-Path $guestSdk "bin/ChannelReplay/release_$framework/ChannelReplay.dll"
        $guestHash = Get-ReplayDigest $guest
        $report.guests[$framework] = $guestHash
        $report.cases[$framework] = [ordered]@{}
        foreach ($selector in $expected.Keys) {
            $key = "$framework/$selector"
            $rows = [ordered]@{}
            $report.cases[$framework][$selector] = $rows
            $lines = $expected[$selector]
            $rows.desktop = Invoke-Observation "$framework.$selector.desktop" $dotnet @('--fx-version', $versions[$framework], $guest, $selector) $lines
            if (!$rows.desktop.matchedDesktop) { $failures.Add("$key desktop output differs from expected.json.") }

            if ($pinnedLean -and $framework -ceq 'net10.0') {
                $rows.lean = Invoke-Observation "$framework.$selector.lean" $lean @('-l', (Split-Path $guest), '-l', $bcl, '-e', "ChannelReplay::$selector", 'ChannelReplay') ($lines + 'ok!')
                if ($baseline.leanNegative.Contains($selector)) {
                    $rows.lean.matchesPinnedNegative = !$rows.lean.processError -and
                        $rows.lean.exitHex -ceq $baseline.leanNegative[$selector] -and
                        $rows.lean.stdout -ceq '' -and $rows.lean.stderrLength -eq 0
                    if (!$rows.lean.matchesPinnedNegative) { $failures.Add("$key changed its pinned LeanCLR failure.") }
                }
                elseif (!$rows.lean.matchedDesktop) {
                    $failures.Add("$key differs on the pinned LeanCLR runtime.")
                }
            }

            foreach ($name in $runners.Keys) {
                $rows[$name] = Invoke-Observation "$framework.$selector.$name" $dotnet @($runners[$name], $guest, 'ChannelReplay', $selector, 'default') $lines
                if ($name -ceq 'source' -and !$rows[$name].matchedDesktop) {
                    $failures.Add("$key differs on current WindEngine source.")
                }
                if ($name -ceq 'frozen') {
                    $member = $baseline.windUnavailableMember[$selector]
                    $rows.frozen.matchesPinnedNegative = !$rows.frozen.processError -and
                        $rows.frozen.exitHex -ceq $baseline.windExitHex -and $rows.frozen.stdout -ceq '' -and
                        $rows.frozen.diagnostic -clike '*VmFaultException:*unavailable framework call*' -and
                        $member -and $rows.frozen.diagnostic.Contains($member, [StringComparison]::Ordinal)
                    if (!$rows.frozen.matchesPinnedNegative) { $failures.Add("$key changed its prior WindEngine failure.") }
                }
            }
        }
        if ((Get-ReplayDigest $guest) -cne $guestHash) { $failures.Add("$framework guest changed during replay.") }
    }
}

$report.failures = @($failures.ToArray())
$report.totals = [ordered]@{}
foreach ($name in 'desktop','lean','frozen','source') {
    $observations = @(foreach ($group in $report.cases.Values) {
        foreach ($case in $group.Values) {
            if ($case.Contains($name)) { $case[$name] }
        }
    })
    if ($observations.Count) {
        $report.totals[$name] = [ordered]@{
            executed = $observations.Count
            matchedDesktop = @($observations | Where-Object { $_.matchedDesktop }).Count
            matchedPinnedNegative = @($observations | Where-Object { $_.matchesPinnedNegative }).Count
        }
    }
}
$receipt = Join-Path $out 'results.json'
$report | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $receipt
if ($failures.Count) {
    $failures | Write-Output
    throw "Channels replay found $($failures.Count) difference(s). See $receipt and the process logs."
}
Write-Output "Completed $($expected.Count) channel probes per target framework. See $receipt."
