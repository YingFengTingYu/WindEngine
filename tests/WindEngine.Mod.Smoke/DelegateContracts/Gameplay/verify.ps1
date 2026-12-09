[CmdletBinding(DefaultParameterSetName = 'Managed')]
param(
    [string] $OutputDirectory,
    [string] $WindEngineVersion,
    [string] $GuestDirectory,
    [string] $FrameworkMapDirectory,
    [switch] $UseRewardPool,
    [switch] $UseAwardBinder,
    [Parameter(ParameterSetName = 'Managed')] [switch] $UsePackagedBackend,
    [Parameter(ParameterSetName = 'Native', Mandatory)] [string] $Player,
    [Parameter(ParameterSetName = 'Native', Mandatory)] [ValidateSet('x64', 'x86')] [string] $Architecture
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repo 'artifacts/coin-game-delegates'
    if ($Player) { $OutputDirectory = Join-Path $OutputDirectory "native-$Architecture" }
}
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
$frameworks = 'net10.0', 'net11.0'
$package = $null

if ($Player) {
    $playerPath = (Resolve-Path -LiteralPath $Player).Path
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($playerPath))
    try {
        $headers = $pe.PEHeaders
        $machine = '{0:X4}' -f [uint16]$headers.CoffHeader.Machine
        $cliHeaderRva = $headers.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
        $expectedMachine = @{ x64 = '8664'; x86 = '014C' }[$Architecture]
        if ($machine -ne $expectedMachine -or $cliHeaderRva -ne 0 -or $headers.CorHeader) {
            throw "Expected native $Architecture PE. Found machine $machine and CLI header RVA $cliHeaderRva."
        }
    } finally {
        $pe.Dispose()
    }

} else {
    $playerFlags = @(if ($UsePackagedBackend) { '-p:IncludeDelegateReplay=true' } else { '-p:UseSourceModBackend=true' })
    if ($WindEngineVersion) { $playerFlags += "-p:WindEngineVersion=$WindEngineVersion" }
    dotnet build (Join-Path $repo 'samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj') @flags @playerFlags
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the managed CoinGame player.' }
    $playerPath = Join-Path $sdk 'bin/Hello.Mod.Game/release/Hello.Mod.Game.dll'
}

if ($Player -or $UsePackagedBackend) {
    $playerInfo = if ($Player) { & $playerPath --delegate-player-info } else { dotnet $playerPath --delegate-player-info }
    $expectedDynamicCode = if ($Player) { 'False' } else { 'True' }
    $reportedArchitecture, $dynamicCode, $assemblyVersion = "$playerInfo" -split ' ', 3
    if ($LASTEXITCODE -ne 0 -or $dynamicCode -cne $expectedDynamicCode -or !$assemblyVersion -or
        ($Architecture -and $reportedArchitecture -ne $Architecture)) {
        throw "Unexpected player info '$playerInfo'. Build with IncludeDelegateReplay=true."
    }
    $Architecture = $reportedArchitecture.ToLowerInvariant()
    $actualVersion = ($assemblyVersion -split '\+', 2)[0]
    if ($WindEngineVersion -and $WindEngineVersion -ne $actualVersion) {
        throw "Expected WindEngine.Mod.DotNet $WindEngineVersion. The player uses $actualVersion."
    }
    $WindEngineVersion = $actualVersion
    $archive = Join-Path $repo "artifacts/packages/WindEngine.Mod.DotNet.$WindEngineVersion.nupkg"
    $package = [ordered]@{
        version = $WindEngineVersion
        sha256 = (Get-FileHash -LiteralPath $archive).Hash
        assemblyInformationalVersion = $assemblyVersion
    }
}

if (!$GuestDirectory) {
    $guestFlags = @()
    if ($UseRewardPool) { $guestFlags += '-p:UseRewardPool=true' }
    if ($UseAwardBinder) { $guestFlags += '-p:UseAwardBinder=true' }
    if ($Player -or $UsePackagedBackend) { $guestFlags += "-p:ModPackageVersion=$WindEngineVersion" }
    dotnet build (Join-Path $PSScriptRoot 'DelegateAwards.csproj') @flags @guestFlags
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the external CoinGame guests.' }
    $GuestDirectory = Join-Path $out 'guests'
    foreach ($framework in $frameworks) {
        $directory = [IO.Directory]::CreateDirectory((Join-Path $GuestDirectory $framework)).FullName
        Copy-Item -LiteralPath (Join-Path $sdk "bin/DelegateAwards/release_$framework/CSharpAwards.dll") -Destination $directory -Force
    }
}
$guests = @{}
foreach ($framework in $frameworks) {
    $guests[$framework] = (Resolve-Path -LiteralPath (Join-Path $GuestDirectory "$framework/CSharpAwards.dll")).Path
}

$playerDirectory = Split-Path -LiteralPath $playerPath
$playerName = Split-Path -Leaf $playerPath
$playerHash = (Get-FileHash -LiteralPath $playerPath).Hash
$playerPrefix = [IO.Path]::TrimEndingDirectorySeparator($playerDirectory) + [IO.Path]::DirectorySeparatorChar
$comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
if ($out -eq $playerDirectory -or $out.StartsWith($playerPrefix, $comparison)) {
    throw 'Use an output directory outside the player directory.'
}

function Start-CoinGame($Directory, $LogName, [string[]]$Arguments) {
    $executable = Join-Path $Directory $playerName
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lines = @(if ($Player) { & $executable @Arguments 2>"$out/$LogName.stderr.log" }
        else { dotnet $executable @Arguments 2>"$out/$LogName.stderr.log" })
    $exitCode = $LASTEXITCODE
    $clock.Stop()
    [IO.File]::WriteAllLines("$out/$LogName.stdout.log", [string[]]$lines)
    return @{ ExitCode = $exitCode; Lines = $lines; ElapsedMilliseconds = $clock.ElapsedMilliseconds }
}

$control = Start-CoinGame $playerDirectory 'original'
$frames = @($control.Lines -cmatch 'award= *\d+ total= *\d+ bar= *\d+px$')
if ($control.ExitCode -or $frames.Count -ne 11 -or $frames[-1] -cnotmatch '^Resume base game +award=11 total=181 bar=11px$' -or
    $control.Lines[-1] -cne 'PASS WindEngine player Mod game loop') {
    throw "The original CoinGame replay did not produce the expected 11 frames. See $out."
}

$replays = foreach ($initial in $frameworks) {
    $replacement = ($frameworks -cne $initial)[0]
    $name = "$initial-to-$replacement"
    $run = [IO.Directory]::CreateDirectory((Join-Path $out $name)).FullName
    Get-ChildItem -LiteralPath $playerDirectory -Force | Copy-Item -Destination $run -Recurse -Force
    if ((Get-FileHash -LiteralPath (Join-Path $run $playerName)).Hash -ne $playerHash) {
        throw "The copied $name player differs from $playerPath."
    }
    $initialPackage = Join-Path $run 'mods/CSharpAwards'
    $replacementRoot = Join-Path $run 'replacement'
    $replacementPackage = [IO.Directory]::CreateDirectory((Join-Path $replacementRoot 'CSharpAwards')).FullName
    $initialGuest = $guests[$initial]
    $replacementGuest = $guests[$replacement]
    Copy-Item -LiteralPath $initialGuest -Destination $initialPackage -Force
    Copy-Item -LiteralPath $replacementGuest -Destination $replacementPackage -Force
    Copy-Item -LiteralPath (Join-Path $initialPackage 'MathNet.Numerics.dll') -Destination $replacementPackage -Force
    $initialHash = (Get-FileHash -LiteralPath (Join-Path $initialPackage 'CSharpAwards.dll')).Hash
    $replacementHash = (Get-FileHash -LiteralPath (Join-Path $replacementPackage 'CSharpAwards.dll')).Hash
    if ($initialHash -ne (Get-FileHash -LiteralPath $initialGuest).Hash -or $replacementHash -ne (Get-FileHash -LiteralPath $replacementGuest).Hash) {
        throw "The staged $name guest DLLs differ from the original fixtures."
    }

    $expected = foreach ($line in $control.Lines) {
        switch -Wildcard -CaseSensitive ($line) {
            '+ C# DLL *' { "Delegate awards (${initial}): 34" }
            'Reload Lua *' { "Delegate awards (${replacement}): 36" }
            'Unload JavaScript *' { "Delegate awards (${replacement}): 21" }
        }
        $line
    }
    $replay = Start-CoinGame $run $name @('--csharp-replacement', $replacementRoot)
    $matched = $replay.ExitCode -eq 0 -and ($replay.Lines -join "`n") -ceq ($expected -join "`n")
    [pscustomobject][ordered]@{
        initial = $initial
        replacement = $replacement
        initialGuestSha256 = $initialHash
        replacementGuestSha256 = $replacementHash
        exitCode = $replay.ExitCode
        elapsedMilliseconds = $replay.ElapsedMilliseconds
        matched = $matched
        awardCalls = @($replay.Lines -clike 'Delegate awards (*)*')
    }
}

$frameworkMap = $null
if ($FrameworkMapDirectory) {
    $fixture = (Resolve-Path -LiteralPath $FrameworkMapDirectory).Path
    $referenceLines = @(Get-Content -LiteralPath (Join-Path $fixture 'expected.txt'))
    $result = Start-CoinGame $playerDirectory 'framework-map' @('--framework-map', $fixture)
    $expected = $referenceLines + "PASS framework interface maps matched $($referenceLines.Count) lines from the desktop CLR."
    $frameworkMap = [ordered]@{
        guestSha256 = (Get-FileHash -LiteralPath (Join-Path $fixture 'FrameworkMap.dll')).Hash
        adapterSha256 = (Get-FileHash -LiteralPath (Join-Path $fixture 'Adapter.dll')).Hash
        expectedSha256 = (Get-FileHash -LiteralPath (Join-Path $fixture 'expected.txt')).Hash
        exitCode = $result.ExitCode
        elapsedMilliseconds = $result.ElapsedMilliseconds
        caseCount = @($referenceLines -cmatch '^[A-Za-z]+$').Count
        lineCount = $referenceLines.Count
        matched = $result.ExitCode -eq 0 -and ($result.Lines -join "`n") -ceq ($expected -join "`n")
    }
}
if ((Get-FileHash -LiteralPath $playerPath).Hash -ne $playerHash) { throw "The input player changed during replay: $playerPath." }
$report = [ordered]@{
    package = $package
    architecture = $Architecture
    peMachine = $machine
    cliHeaderRva = $cliHeaderRva
    playerSha256 = $playerHash
    privateDependencySha256 = (Get-FileHash -LiteralPath (Join-Path $playerDirectory 'mods/CSharpAwards/MathNet.Numerics.dll')).Hash
    originalElapsedMilliseconds = $control.ElapsedMilliseconds
    frames = $frames
    replays = $replays
    frameworkMap = $frameworkMap
}
if (!$Player) {
    $report.backendSha256 = (Get-FileHash -LiteralPath (Join-Path $playerDirectory 'WindEngine.Mod.DotNet.dll')).Hash
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')
if ($replays | Where-Object { !$_.matched }) { throw "The CoinGame delegate replays differed. See $out." }
if ($frameworkMap -and !$frameworkMap.matched) { throw "The framework interface map replay differed. See $out." }
Write-Output "Both external guests reproduced all 11 CoinGame frames and replaced each other during play. Results at $out/comparison.json."
if ($frameworkMap) { Write-Output "All $($frameworkMap.caseCount) framework interface map cases matched the desktop CLR." }
