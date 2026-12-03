param(
    [string]$OutputDirectory,
    [string]$FixtureRoot,
    [string]$ModPackageVersion,
    [switch]$SkipWind,
    [ValidateRange(1,120)][int]$TimeoutSeconds = 12
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
$oracle = Join-Path $PSScriptRoot '../../CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-framework-map' }
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
$entry = 'FrameworkMapCases'

function Invoke-Fixture([string]$program, [string[]]$arguments, [string]$name) {
    $start = [Diagnostics.ProcessStartInfo]::new($program)
    $start.WorkingDirectory = $out
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $timeout = !$process.WaitForExit($TimeoutSeconds * 1000)
        if ($timeout) { $process.Kill($true); $process.WaitForExit() }
        $log = Join-Path $out "$name.log"
        [IO.File]::WriteAllText($log, $stdout.GetAwaiter().GetResult())
        [IO.File]::WriteAllText((Join-Path $out "$name.stderr.log"), $stderr.GetAwaiter().GetResult())
        return @{ exit = $process.ExitCode; timeout = $timeout; lines = [IO.File]::ReadAllLines($log) }
    }
    finally { $process.Dispose() }
}

dotnet build (Join-Path $PSScriptRoot 'FrameworkMap.csproj') @build
if ($LASTEXITCODE) { throw 'Building the framework interface map guest failed.' }
$guest = Join-Path $sdk 'bin/FrameworkMap/release/FrameworkMap.dll'
$desktop = Invoke-Fixture dotnet @($guest) desktop
if ($desktop.exit -or $desktop.timeout) { throw "Desktop CLR failed. See $out/desktop.stderr.log." }

$desktopCases = [ordered]@{}
foreach ($line in $desktop.lines) {
    if ($line -cmatch '^[A-Za-z]+$') {
        $case = $line
        $desktopCases.Add($case, [Collections.Generic.List[string]]::new())
    }
    else { $desktopCases[$case].Add($line) }
}
if ($desktopCases.Count -ne 20 -or
    $desktopCases.GuestInheritedDisposable -cnotcontains 'delegate.target=12' -or
    $desktopCases.GuestExplicitDisposable -cnotcontains 'delegate.target=20' -or
    $desktopCases.GuestStaticTryParse -cnotcontains 'invoke.target=True/4' -or
    $desktopCases.GuestDefaultCheckedOperator -cnotcontains 'invoke.target=9' -or
    $desktopCases.GuestDefaultCheckedMultiply -cnotcontains 'constrained=20' -or
    $desktopCases.GuestOverriddenCheckedMultiply -cnotcontains 'invoke.interface=20' -or
    $desktopCases.GuestOverriddenCheckedMultiply -cnotcontains 'invoke.target=21' -or
    $desktopCases.GuestOverriddenCheckedMultiply -cnotcontains 'constrained=21' -or
    $desktopCases.FrameworkListOfGuestValues -cnotcontains 'delegate.target=34' -or
    $desktopCases.FrameworkArray -cnotcontains 'invoke.target=wind' -or
    $desktopCases.FrameworkArrayOperationsReplay -cnotcontains 'shifted=7/-1/-3/IndexOutOfRangeException' -or
    $desktopCases.FrameworkArrayOperationsReplay -cnotcontains 'grid-clear=0' -or
    $desktopCases.FrameworkGenericArrayRejection -cnotcontains 'map=!System.ArgumentException/null/Interface maps for generic interfaces on arrays cannot be retrieved.' -or
    $desktopCases.FrameworkMissingArrayInterface -cnotcontains 'map=!System.ArgumentException/null/Interface not found.') {
    throw "Incomplete Desktop CLR baseline. See $out/desktop.log."
}

$baseline = Get-Content -Raw -LiteralPath (Join-Path $oracle 'upstream-baseline.json') | ConvertFrom-Json
$cli = Join-Path $FixtureRoot 'archives/coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $FixtureRoot "archives/leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$corelib = Join-Path $bcl 'System.Private.CoreLib.dll'
$receipt = [ordered]@{ guestSha256 = (Get-FileHash -LiteralPath $guest).Hash; cases = [ordered]@{} }
$pinned = (Test-Path -LiteralPath $cli) -and (Test-Path -LiteralPath $corelib)
if ($pinned) {
    $receipt.leanClrSha256 = (Get-FileHash -LiteralPath $cli).Hash
    $receipt.coreLibSha256 = (Get-FileHash -LiteralPath $corelib).Hash
    if ($receipt.leanClrSha256 -ne $baseline.cliSha256 -or $receipt.coreLibSha256 -ne $baseline.coreLibSha256) {
        throw 'The LeanCLR executable or CoreLib differs from the pinned hashes.'
    }
    $cli = (Resolve-Path -LiteralPath $cli).Path
    $bcl = (Resolve-Path -LiteralPath $bcl).Path
}
else { Write-Output 'Pinned LeanCLR executable and CoreLib were unavailable.' }

$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
if (!$SkipWind) {
    $runnerBuild = $build
    if ($ModPackageVersion) {
        $runnerBuild += "-p:ModPackageVersion=$ModPackageVersion"
        $receipt.modPackageVersion = $ModPackageVersion
    }
    dotnet build (Join-Path $oracle 'WindRunner.csproj') @runnerBuild
    if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }
    $backend = Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll'
    $receipt.windSha256 = (Get-FileHash -LiteralPath $backend).Hash
    $selectors = @(dotnet $runner --selectors $guest $entry | Where-Object { $_ -cne 'Run' })
    if ($LASTEXITCODE -or ($selectors -join "`n") -cne ($desktopCases.Keys -join "`n")) {
        throw 'Desktop CLR and compiled guest list different case selectors.'
    }
    $replay = [IO.Directory]::CreateDirectory((Join-Path $out 'replay')).FullName
    Copy-Item -LiteralPath $guest -Destination $replay
    Copy-Item -LiteralPath (Join-Path $out 'desktop.log') -Destination (Join-Path $replay 'expected.txt')
    $adapter = Join-Path $replay 'Adapter.dll'
    dotnet $runner --emit-adapter $guest $entry Run $adapter
    if ($LASTEXITCODE) { throw 'Writing the playback adapter failed.' }
    $receipt.adapterSha256 = (Get-FileHash -LiteralPath $adapter).Hash
}

$different = [Collections.Generic.List[string]]::new()
$leanMatches = 0
foreach ($case in $desktopCases.Keys) {
    $expected = $desktopCases[$case] -join "`n"
    $row = [ordered]@{ desktopObservations = $desktopCases[$case].Count }
    $receipt.cases[$case] = $row
    if ($pinned) {
        $lean = Invoke-Fixture $cli @('-l', (Split-Path $guest), '-l', $bcl, '-e', "$entry`::$case", 'FrameworkMap') "leanclr.$case"
        $leanOutput = ($lean.lines | Where-Object { $_ -cmatch '^[A-Za-z][A-Za-z0-9._-]*=' }) -join "`n"
        $leanMatch = !$lean.exit -and !$lean.timeout -and ($leanOutput -ceq $expected)
        if ($leanMatch) { $leanMatches++ }
        $row.leanClr = [ordered]@{
            exit = $lean.exit
            timeout = $lean.timeout
            matches = $leanMatch
            map = $lean.lines | Where-Object { $_.StartsWith('map=') } | Select-Object -First 1
            diagnostic = $lean.lines | Where-Object { $_.StartsWith('[ERROR]') } | Select-Object -First 1
        }
    }
    if (!$SkipWind) {
        $wind = Invoke-Fixture dotnet @($runner, $guest, $entry, $case, 'default') "wind.$case"
        $windMatch = !$wind.exit -and !$wind.timeout -and (($wind.lines -join "`n") -ceq $expected)
        if (!$windMatch) { $different.Add($case) }
        $row.wind = [ordered]@{ exit = $wind.exit; timeout = $wind.timeout; matches = $windMatch }
    }
}

$receipt | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')
if ($pinned) { Write-Output "Pinned LeanCLR matched $leanMatches of $($desktopCases.Count) Desktop CLR cases." }
if ($different.Count) { throw "Wind differs from Desktop CLR for $($different -join ', '). See $out." }
if (!$SkipWind) { Write-Output "Wind matched all $($desktopCases.Count) Desktop CLR cases." }
