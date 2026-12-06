param(
    [Parameter(Mandatory)][string]$Guest,
    [Parameter(Mandatory)][string]$GuestType,
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string[]]$Cases,
    [string[]]$Dependencies = @(),
    [string[]]$Libraries = @(),
    [string]$ClrHost = 'dotnet',
    [string]$WindHost = $ClrHost,
    [string]$WindProfile = 'default',
    [string]$NativePlayer,
    [string]$ProbePlayer,
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$guestPath = (Resolve-Path -LiteralPath $Guest).Path
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dependencyPaths = @($Dependencies | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
$dependencyNames = @($dependencyPaths | ForEach-Object { [IO.Path]::GetFileName($_) })
$libraryPaths = @($Libraries | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
$libraryArguments = @(foreach ($path in $libraryPaths) { '--library'; $path })
if ($NativePlayer -and ($ProbePlayer -or $libraryPaths.Count)) { throw 'Use the probe player to compare with game-provided libraries.' }
if ($ProbePlayer) {
    $ProbePlayer = (Resolve-Path -LiteralPath $ProbePlayer).Path
    $info = & $ProbePlayer --probe-info
    if ($LASTEXITCODE -or $info -cnotmatch '^X64 False ') { throw "Unexpected native probe player identity '$info'." }
    $player = [ordered]@{ path = $ProbePlayer; info = $info; sha256 = (Get-FileHash $ProbePlayer).Hash }
}
if ($NativePlayer) {
    $NativePlayer = (Resolve-Path -LiteralPath $NativePlayer).Path
    $info = & $NativePlayer --delegate-player-info
    if ($LASTEXITCODE -or $info -cnotmatch '^(X64|X86) False (.+)$') { throw "Unexpected NativeAOT player identity '$info'." }
    $player = [ordered]@{ path = $NativePlayer; info = $info; sha256 = (Get-FileHash $NativePlayer).Hash }
}
if ($CompareLeanClr) {
    $baseline = Get-Content (Join-Path $PSScriptRoot 'upstream-baseline.json') -Raw | ConvertFrom-Json
    $archives = Join-Path $PSScriptRoot '../../../artifacts/coreclr-contracts/archives'
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    if ((Get-FileHash $lean).Hash -ne $baseline.cliSha256 -or
        (Get-FileHash (Join-Path $bcl 'System.Private.CoreLib.dll')).Hash -ne $baseline.coreLibSha256) {
        throw 'Unexpected LeanCLR CLI or CoreLib.'
    }
}

function Invoke-Case($Program, [string[]]$Arguments, $Log) {
    $lines = @(& $Program @Arguments 2>"$Log.stderr.log")
    $code = $LASTEXITCODE
    [IO.File]::WriteAllLines("$Log.stdout.log", [string[]]$lines)
    @{ lines = $lines; exit = $code }
}

$results = foreach ($case in $Cases) {
    $log = Join-Path $out $case
    $clr = Invoke-Case $ClrHost @($guestPath, $case) "$log.clr"
    if ($clr.exit -or !$clr.lines.Count) { throw "Desktop CLR fixture $case failed. See $log.clr.stderr.log." }
    [string[]]$expected = $clr.lines
    $wind = Invoke-Case $WindHost (@($runnerPath, $guestPath, $GuestType, $case, $WindProfile) + $dependencyPaths + $libraryArguments) "$log.wind"
    $row = [ordered]@{ case = $case; observations = $expected.Count; windExit = $wind.exit
        windMatched = !$wind.exit -and [Linq.Enumerable]::SequenceEqual([string[]]$wind.lines, $expected) }
    if ($CompareLeanClr) {
        $lookup = @('-l', (Split-Path $guestPath), '-l', $bcl)
        foreach ($dir in ($dependencyPaths | Split-Path | Sort-Object -Unique)) { $lookup += @('-l', $dir) }
        $upstream = Invoke-Case $lean ($lookup + @('-e', "${GuestType}::$case", [IO.Path]::GetFileNameWithoutExtension($Guest))) "$log.lean"
        $row.leanMatched = !$upstream.exit -and [Linq.Enumerable]::SequenceEqual([string[]]$upstream.lines, [string[]]($expected + 'ok!'))
    }
    if ($NativePlayer) {
        $stage = [IO.Directory]::CreateDirectory((Join-Path $out $case)).FullName
        Copy-Item -LiteralPath $guestPath -Destination (Join-Path $stage 'FrameworkMap.dll')
        foreach ($dep in $dependencyPaths) { Copy-Item -LiteralPath $dep -Destination $stage }
        dotnet $runnerPath --emit-adapter $guestPath $GuestType $case (Join-Path $stage 'Adapter.dll')
        if ($LASTEXITCODE) { throw "Could not build a callback for $case." }
        [IO.File]::WriteAllLines((Join-Path $stage 'expected.txt'), $expected)
        $native = Invoke-Case $NativePlayer (@('--framework-map', $stage) + $dependencyNames) "$log.native"
        $trailer = "PASS framework interface maps matched $($expected.Count) lines from the desktop CLR."
        $row.nativeExit = $native.exit
        $row.nativeMatched = !$native.exit -and [Linq.Enumerable]::SequenceEqual([string[]]$native.lines, [string[]]($expected + $trailer))
    }
    if ($ProbePlayer) {
        $adapter = "$log.Adapter.dll"
        & $WindHost $runnerPath --emit-adapter $guestPath $GuestType $case $adapter
        if ($LASTEXITCODE) { throw "Could not build a callback for $case." }
        $native = Invoke-Case $ProbePlayer (@('--probe', $guestPath, $adapter, $WindProfile) + $dependencyPaths + $libraryArguments) "$log.native"
        $row.nativeExit = $native.exit
        $row.nativeMatched = !$native.exit -and [Linq.Enumerable]::SequenceEqual([string[]]$native.lines, $expected)
    }
    [pscustomobject]$row
}
$summary = [ordered]@{
    guestSha256 = (Get-FileHash $guestPath).Hash
    dependencies = @($dependencyPaths | ForEach-Object { [ordered]@{ name = [IO.Path]::GetFileName($_); sha256 = (Get-FileHash $_).Hash } })
    libraries = @($libraryPaths | ForEach-Object { [ordered]@{ name = [IO.Path]::GetFileName($_); sha256 = (Get-FileHash $_).Hash } })
    coreSha256 = if (Test-Path -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedILInterpreter.dll')) {
        (Get-FileHash -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedILInterpreter.dll')).Hash
    } elseif (Test-Path -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedIL.dll')) {
        (Get-FileHash -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedIL.dll')).Hash
    }
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $runnerPath) 'WindEngine.Mod.DotNet.dll')).Hash
    clrHost = (Get-Command $ClrHost).Source
    windHost = (Get-Command $WindHost).Source
    windProfile = $WindProfile
    player = $player
    leanClrRevision = $baseline.revision
    cases = @($results)
}
$summary | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $out 'comparison.json')
if ($results | Where-Object { !$_.windMatched -or (($NativePlayer -or $ProbePlayer) -and !$_.nativeMatched) -or ($CompareLeanClr -and !$_.leanMatched) }) {
    throw "Fixture observations differ. See $out/comparison.json."
}
Write-Output "$($results.Count) cases matched the desktop CLR. See $out/comparison.json."
