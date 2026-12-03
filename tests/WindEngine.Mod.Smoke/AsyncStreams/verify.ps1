#Requires -Version 7.4
param(
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-channels/async-streams/replay",
    [string]$FixtureRoot = "$PSScriptRoot/../../../artifacts/coreclr-contracts",
    [string]$ModPackageVersion
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dotnet = (Get-Command dotnet).Source
$oracle = "$PSScriptRoot/../CoreClrOracle"
$upstream = Get-Content "$oracle/upstream-baseline.json" -Raw | ConvertFrom-Json
$lean = (Resolve-Path "$FixtureRoot/archives/coreclr-runner/bin/leanrun.exe").Path
$libraries = (Resolve-Path "$FixtureRoot/archives/leanclr-$($upstream.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0").Path
if ((Get-ReplayDigest $lean) -ne $upstream.cliSha256 -or
    (Get-ReplayDigest "$libraries/System.Private.CoreLib.dll") -ne $upstream.coreLibSha256) {
    throw 'LeanCLR runner or framework differs from the pinned baseline.'
}

& $dotnet build "$PSScriptRoot/AsyncStreams.csproj" -c Release --artifacts-path "$out/guests" -v:q
if ($LASTEXITCODE) { throw 'Guest build failed.' }
[string[]]$package = @()
if ($ModPackageVersion) { $package = @("-p:ModPackageVersion=$ModPackageVersion") }
& $dotnet build "$oracle/WindRunner.csproj" -c Release --artifacts-path "$out/runner" -v:q @package
if ($LASTEXITCODE) { throw 'WindRunner build failed.' }
$runner = "$out/runner/bin/WindRunner/release/WindRunner.dll"
$versions = [ordered]@{'net10.0' = '10.0.15'; 'net11.0' = '11.0.0'}
$expected = [ordered]@{ImmediateAndDeferred='1'; EarlyDispose='2'; Cancellation='1'; ConsumeGuestIterator='20'; SourceVersions='4'}
$results = foreach ($framework in $versions.Keys) {
    $guest = "$out/guests/bin/AsyncStreams/release_$framework/AsyncStreams.dll"
    $digest = Get-ReplayDigest $guest
    foreach ($selector in $expected.Keys) {
        $label = "$framework.$selector"
        $clr = Invoke-ReplayProcess $dotnet @('--fx-version', $versions[$framework], $guest, $selector) $out "$out/$label.clr"
        $wind = Invoke-ReplayProcess $dotnet @($runner, $guest, 'AsyncStreams', $selector, 'default') $out "$out/$label.wind"
        $leanMatches = $null
        if ($framework -eq 'net10.0') {
            $original = Invoke-ReplayProcess $lean @('-l', (Split-Path $guest), '-l', $libraries, '-e', "AsyncStreams::$selector", 'AsyncStreams') $out "$out/$label.lean"
            $leanMatches = $original.exit -eq 0 -and !$original.errorText -and ($original.lines -join '|') -ceq "$($expected[$selector])|ok!"
        }
        [pscustomobject]@{framework=$framework; selector=$selector; guestSha256=$digest; value=$expected[$selector]
            clr=$clr.exit -eq 0 -and !$clr.errorText -and ($clr.lines -join '|') -ceq $expected[$selector]
            wind=$wind.exit -eq 0 -and !$wind.errorText -and ($wind.lines -join '|') -ceq $expected[$selector]
            lean=$leanMatches}
    }
}
$results | ConvertTo-Json | Set-Content "$out/results.json" -Encoding utf8NoBOM
if ($results.Where({!$_.clr -or !$_.wind -or $_.lean -eq $false}).Count) { throw "Async stream mismatch. See $out/results.json." }
$results | Format-Table framework, selector, value, clr, wind, lean
