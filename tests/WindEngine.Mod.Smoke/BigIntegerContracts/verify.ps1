#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet/dotnet.exe'),
    [string[]]$Cases,
    [switch]$CompareLeanClr,
    [switch]$WithLibraries,
    [string[]]$GameLibraries,
    [ValidateRange(1, 30)][int]$GameLibraryTimeoutSeconds = 1,
    [switch]$AllowDifferences,
    [switch]$RequireGameLibraryMatch,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = Split-Path -Parent $PSScriptRoot
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$oracle = Join-Path $tests 'CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/big-integer-contracts/source' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
$selectors = 'AccumulateScore', 'ScoreText', 'SaveBytes', 'ScoreRange', 'GenericScore', 'ScoreStorage', 'ScoreTypeIdentity',
    'ScoreUtf8', 'Utf8DefaultDispatch', 'Utf8DefaultTryParse'
if ($Cases) {
    $known = $selectors + 'Utf8ShortDestinationEffects'
    $unknown = @($Cases | Where-Object { $_ -cnotin $known })
    if ($unknown.Count) { throw "Unrecognized BigInteger selectors: $($unknown -join ', ')." }
    $selectors = @($known | Where-Object { $_ -cin $Cases })
}

$desktop = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
& $desktop build "$PSScriptRoot/Guest/BigScoreProbe.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the BigInteger guest failed.' }
if (!$Runner) {
    & $desktop build "$oracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$runnerDirectory = Split-Path $Runner -Parent
$backendHash = (Get-FileHash -LiteralPath "$runnerDirectory/WindEngine.Mod.DotNet.dll").Hash
$hosts = [ordered]@{ x64 = $desktop }
if ($X86Dotnet) { $hosts.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }
foreach ($architecture in $hosts.Keys) {
    $info = @(& $hosts[$architecture] --info)
    if ($LASTEXITCODE -or ($info -join "`n") -notmatch "Architecture:\s+$architecture") {
        throw "Expected an $architecture .NET host for the comparison."
    }
    $info | Set-Content -LiteralPath "$out/$architecture.desktop-info.txt"
}

$gameInputs = [ordered]@{}
if ($WithLibraries -or $GameLibraries -or $RequireGameLibraryMatch) {
    if (!$GameLibraries) {
        $runtime = Join-Path (Split-Path $desktop -Parent) 'shared/Microsoft.NETCore.App'
        $pin = Get-Content "$oracle/upstream-baseline.json" -Raw | ConvertFrom-Json
        $leanRuntime = "$repo/artifacts/coreclr-contracts/archives/leanclr-$($pin.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
        $GameLibraries = "$runtime/10.0.15/System.Runtime.Numerics.dll", "$leanRuntime/System.Runtime.Numerics.dll",
            "$runtime/11.0.0/System.Runtime.Numerics.dll"
    }
    $gameInputs.default = $null
    foreach ($path in $GameLibraries) {
        $image = (Resolve-Path -LiteralPath $path).Path
        $version = [Reflection.AssemblyName]::GetAssemblyName($image).Version
        $gameInputs["library-$($gameInputs.Count)"] = @{
            path = $image; sha256 = (Get-FileHash -LiteralPath $image).Hash; frameworkMajor = $version.Major
        }
    }
    & $desktop build "$PSScriptRoot/Game/BigScoreGame.csproj" @flags "-p:WindRunnerDirectory=$runnerDirectory"
    if ($LASTEXITCODE) { throw 'Building the BigInteger game host failed.' }
    $gameDirectory = "$out/sdk/bin/BigScoreGame/release"
    if ((Get-FileHash -LiteralPath "$gameDirectory/WindEngine.Mod.DotNet.dll").Hash -ne $backendHash) {
        throw 'The game and runner use different interpreter binaries.'
    }
}

function Invoke-GameCase([string]$HostPath, [string]$Guest, [string]$Adapter, [string]$Selector, [string]$Directory,
    [string]$Mode, [string[]]$Expected) {
    $arguments = @('--fx-version', '10.0.15', "$gameDirectory/BigScoreGame.dll", $Guest, $Adapter)
    $library = $gameInputs[$Mode]
    if ($library) { $arguments += @($library.path, $GameLibraryTimeoutSeconds.ToString([CultureInfo]::InvariantCulture)) }
    $log = Join-Path $Directory "$Selector.$Mode"
    $lines = @(& $HostPath @arguments 2> "$log.stderr.log")
    $code = $LASTEXITCODE
    [IO.File]::WriteAllLines("$log.stdout.log", [string[]]$lines)
    $trace = @(Get-Content -LiteralPath "$log.stderr.log")
    $before = @($trace | Where-Object { $_ -cmatch '^host CLR numerics loaded before reload: (True|False)$' })
    $after = @($trace | Where-Object { $_ -cmatch '^host CLR numerics loaded after replay: (True|False)$' })
    if ($before.Count -ne 1 -or $after.Count -ne 1) {
        throw "The game host did not record its loaded assemblies for $Selector/$Mode. See $log.stderr.log."
    }
    if ($library -and $trace -cnotcontains "game library SHA-256=$($library.sha256) readyToRun=True") {
        throw "The game host did not receive the recorded ReadyToRun input for $Selector/$Mode. See $log.stderr.log."
    }
    $packageLoaded = $trace -ccontains 'game package loaded'
    $matched = !$code -and [Linq.Enumerable]::SequenceEqual([string[]]$lines, $Expected)
    $firstFailure = $trace | Where-Object { $_ -match 'VmFaultException|VmLimitException|BadImageFormatException' } | Select-Object -First 1
    $phase = if ($matched) { 'matched' }
        elseif ($firstFailure -like '*VmLimitException*') { 'execution budget' }
        elseif ($packageLoaded) { 'invocation' }
        elseif ($firstFailure -like '*Missing package dependency*') { 'assembly resolution' }
        elseif ($firstFailure -like '*unavailable framework call*') { 'reachable IL validation' }
        else { 'package load' }
    [ordered]@{
        selector = $Selector; mode = $Mode; exit = $code; librarySha256 = $library.sha256
        packageLoaded = $packageLoaded; matched = $matched; phase = $phase; firstFailure = $firstFailure
        hostNumericsBeforeReload = $before[0].EndsWith('True', [StringComparison]::Ordinal)
        hostNumericsAfterReplay = $after[0].EndsWith('True', [StringComparison]::Ordinal)
    }
}

$reports = [ordered]@{}
$gameReports = [ordered]@{}
$failures = [Collections.Generic.List[string]]::new()
$leanDifferences = [Collections.Generic.List[string]]::new()
$gameDifferences = [Collections.Generic.List[string]]::new()
$frameworks = 'net10.0', 'net11.0'
$suites = foreach ($framework in $frameworks) {
    $guest = "$out/sdk/bin/BigScoreProbe/release_$framework/BigScoreProbe.dll"
    $reports[$framework] = [ordered]@{}
    $gameReports[$framework] = [ordered]@{}
    foreach ($architecture in $hosts.Keys) {
        $directory = "$out/$framework/$architecture"
        $lean = $CompareLeanClr -and $architecture -eq 'x64'
        try {
            & "$oracle/compare-guest.ps1" -Guest $guest -GuestType BigScoreProbe -Runner $Runner `
                -Cases $selectors -OutputDirectory $directory -ClrHost $hosts[$architecture] -CompareLeanClr:$lean | Out-Host
        } catch {
            if ($_.Exception.Message -notlike 'Fixture observations differ.*') { throw }
        }
        $report = Get-Content -LiteralPath "$directory/comparison.json" -Raw | ConvertFrom-Json
        $reports[$framework][$architecture] = $report
        foreach ($case in $report.cases) {
            if (!$case.windMatched) { $failures.Add("$framework/$architecture/$($case.case)") }
            if ($lean -and !$case.leanMatched) { $leanDifferences.Add("$framework/$($case.case)") }
        }
        if (!$gameInputs.Count) { continue }
        $frameworkMajor = [int]($framework.Split('.')[0].Substring(3))
        $gameReports[$framework][$architecture] = @(foreach ($selector in $selectors) {
            $adapter = Join-Path $directory "$selector.adapter.dll"
            & $desktop $Runner --emit-adapter $guest BigScoreProbe $selector $adapter | Out-Host
            if ($LASTEXITCODE) { throw "Could not emit the $selector game adapter." }
            $expected = @(Get-Content -LiteralPath "$directory/$selector.clr.stdout.log")
            foreach ($mode in $gameInputs.Keys) {
                if ($gameInputs[$mode] -and $gameInputs[$mode].frameworkMajor -ne $frameworkMajor) { continue }
                $observation = Invoke-GameCase $hosts[$architecture] $guest $adapter $selector $directory $mode $expected
                if (!$observation.matched) { $gameDifferences.Add("$framework/$architecture/$selector/$mode") }
                $observation
            }
        })
    }
    @{ Name = "BigIntegerContracts-$framework"; Guest = $guest; Type = 'BigScoreProbe'; Framework = $framework; Selectors = $selectors }
}

[ordered]@{
    runner = $Runner; runnerSha256 = (Get-FileHash -LiteralPath $Runner).Hash; backendSha256 = $backendHash
    hosts = $hosts; matrices = $reports; leanDifferences = @($leanDifferences); windDifferences = @($failures)
    gameInputs = $gameInputs; gameLibraryTimeoutSeconds = $GameLibraryTimeoutSeconds
    game = $gameReports; gameDifferences = @($gameDifferences)
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$out/comparison.json"

if (!$AllowDifferences -and ($failures.Count -or ($RequireGameLibraryMatch -and $gameDifferences.Count))) {
    throw "BigInteger observations differ. See $out/comparison.json."
}
if ($StagePlayer) {
    foreach ($architecture in $hosts.Keys) {
        & "$tests/MemoryViews/stage-player.ps1" -Runner $Runner -Suites $suites -DesktopArchitecture $architecture `
            -OutputDirectory "$out/player/$architecture"
    }
}
Write-Output "Recorded BigInteger comparisons in $out/comparison.json."
