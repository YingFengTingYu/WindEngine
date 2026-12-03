#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$LeanArchives
)

$ErrorActionPreference = 'Stop'
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$player = [IO.Directory]::CreateDirectory((Join-Path $output 'player')).FullName
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$dotnet = (Get-Command dotnet).Source
$project = Join-Path $PSScriptRoot 'ValueTaskContracts.csproj'
$standardBuild = Join-Path $output 'guest'
$runtimeBuild = Join-Path $output 'runtime-async'

& $dotnet build $project -c Release --artifacts-path $standardBuild -p:Features=runtime-async=off -p:PublishAot=false *> "$output/guest-build.log"
if ($LASTEXITCODE) { throw 'The standard SDK guest build failed.' }
& $dotnet build $project -c Release -f net11.0 --artifacts-path $runtimeBuild -p:Features=runtime-async=on -p:PublishAot=false *> "$output/runtime-async-build.log"
if ($LASTEXITCODE) { throw 'The runtime-async SDK guest build failed.' }

$lean = $null
$upstream = $null
if ($LeanArchives) {
    $archives = (Resolve-Path -LiteralPath $LeanArchives).Path
    $baseline = Get-Content "$PSScriptRoot/../CoreClrOracle/upstream-baseline.json" -Raw | ConvertFrom-Json
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $upstream = [ordered]@{
        revision = $baseline.revision
        cliSha256 = Get-ReplayDigest $lean
        coreLibSha256 = Get-ReplayDigest (Join-Path $bcl 'System.Private.CoreLib.dll')
    }
    if ($upstream.cliSha256 -ne $baseline.cliSha256 -or $upstream.coreLibSha256 -ne $baseline.coreLibSha256) {
        throw 'The LeanCLR binaries differ from the pinned oracle.'
    }
}

$variants = @(
    @{ name = 'net10.0'; tfm = 'net10.0'; desktop = '10.0.15'; runtimeAsync = $false; build = $standardBuild }
    @{ name = 'net11.0'; tfm = 'net11.0'; desktop = '11.0.0'; runtimeAsync = $false; build = $standardBuild }
    @{ name = 'net11.0-runtime-async'; tfm = 'net11.0'; desktop = '11.0.0'; runtimeAsync = $true; build = $runtimeBuild }
)
$expectations = [ordered]@{
    Factories = @('factories: 37, original fault, original token')
    Preserve = @('preserved: 4,19,29, once per source')
    SourceCopies = @('copies: 31,41,51,61')
    AwaitFlags = @('1', '0', '1', '0', '3', '0')
}
$cases = [Collections.Generic.List[object]]::new()
$checks = [Collections.Generic.List[object]]::new()
$failures = [Collections.Generic.List[string]]::new()

function Test-Observation($Actual, [string[]]$Expected) {
    $Actual.exit -eq 0 -and !$Actual.errorText -and ($Actual.lines -join "`n") -ceq ($Expected -join "`n")
}

foreach ($variant in $variants) {
    $stage = [IO.Directory]::CreateDirectory((Join-Path $player $variant.name)).FullName
    $bin = Join-Path $variant.build "bin/ValueTaskContracts/release_$($variant.tfm)"
    foreach ($file in 'ValueTaskContracts.dll','ValueTaskContracts.runtimeconfig.json') {
        Copy-Item -LiteralPath "$bin/$file" -Destination $stage
    }
    $guest = Join-Path $stage 'ValueTaskContracts.dll'
    $guestHash = Get-ReplayDigest $guest
    foreach ($selector in $expectations.Keys) {
        $key = "$($variant.name)/$selector"
        $log = Join-Path $stage $selector
        $expect = if ($selector -eq 'AwaitFlags' -and $variant.runtimeAsync) { @('0', '0', '0', '0', '3', '0') } else { $expectations[$selector] }
        $desktop = Invoke-ReplayProcess $dotnet @('--fx-version', $variant.desktop, $guest, $selector) $stage $log
        $source = Invoke-ReplayProcess $dotnet @($runnerPath, $guest, 'ValueTaskContracts', $selector, 'default') $stage "$log.wind"
        $row = [ordered]@{
            case = $key
            desktopExit = $desktop.exit
            desktopMatchedExpected = Test-Observation $desktop $expect
            windExit = $source.exit
            windMatchedDesktop = Test-Observation $source $desktop.lines
        }
        if ($lean -and $variant.tfm -eq 'net10.0') {
            $leanResult = Invoke-ReplayProcess $lean @('-l', $stage, '-l', $bcl, '-e', "ValueTaskContracts::$selector", 'ValueTaskContracts') $stage "$log.lean"
            $row.leanExit = $leanResult.exit
            $row.leanMatchedDesktop = Test-Observation $leanResult ($desktop.lines + 'ok!')
            if (!$row.leanMatchedDesktop) { $failures.Add("$key differs on the LeanCLR oracle.") }
        }
        $checks.Add($row)
        if (!$row.desktopMatchedExpected) { $failures.Add("$key differs from the fixed desktop expectation.") }
        if (!$row.windMatchedDesktop) { $failures.Add("$key differs on the WindEngine runner.") }

        $adapter = "$log.adapter.dll"
        $generated = Invoke-ReplayProcess $dotnet @($runnerPath, '--emit-adapter', $guest, 'ValueTaskContracts', $selector, $adapter) $stage "$log.adapter"
        if ($generated.exit -ne 0 -or $generated.errorText) { throw "Could not create adapter for $key." }
        $cases.Add([ordered]@{
            suite = $variant.name
            selector = $selector
            targetFramework = $variant.tfm
            compilerRuntimeAsync = $variant.runtimeAsync
            desktopRuntime = $variant.desktop
            guest = [ordered]@{ file = "$($variant.name)/ValueTaskContracts.dll"; sha256 = $guestHash }
            adapter = [ordered]@{ file = "$key.adapter.dll"; sha256 = Get-ReplayDigest $adapter }
            expected = [ordered]@{ file = "$key.stdout.log"; sha256 = Get-ReplayDigest "$log.stdout.log" }
        })
    }
}

[ordered]@{cases = @($cases.ToArray())} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $player 'manifest.json')
$cases | ForEach-Object { "$($_.suite)/$($_.selector)`t$($_.guest.file)`t$($_.adapter.file)`tdefault`t$($_.expected.file)" } |
    Set-Content -LiteralPath (Join-Path $player 'cases.tsv')
[ordered]@{
    backendSha256 = Get-ReplayDigest (Join-Path (Split-Path $runnerPath) 'WindEngine.Mod.DotNet.dll')
    lean = $upstream
    cases = @($checks.ToArray())
    failures = @($failures.ToArray())
} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $output 'results.json')
if ($failures.Count) { throw "ValueTask replay found $($failures.Count) difference(s). See $output/results.json." }
Write-Output "Matched $($cases.Count) ValueTask probes against desktop. See $output/results.json."
