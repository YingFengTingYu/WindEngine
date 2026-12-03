#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $ModPackageVersion,
    [string] $PackageSource,
    [string] $FixturesDirectory,
    [string] $Player,
    [switch] $PublishNative,
    [switch] $ExpectBaselineFailure
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($Player -and $PublishNative) { throw 'Choose an existing player or publish a new player.' }
if (!$OutputDirectory) {
    $repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
    $OutputDirectory = Join-Path $repo 'artifacts/managed-memory-game'
}
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
$common = @('-c', 'Release', '--nologo', '-v:q')
if ($ModPackageVersion) {
    $common += "-p:ModPackageVersion=$ModPackageVersion"
}
if ($PackageSource) {
    $source = (Resolve-Path -LiteralPath $PackageSource).Path
    $common += "-p:RestoreAdditionalProjectSources=$source"
}

$frameworks = 'net10.0', 'net11.0'
$tests = 'cast', 'memory'
if ($FixturesDirectory) {
    $fixtures = (Resolve-Path -LiteralPath $FixturesDirectory).Path
} else {
    $fixtures = [IO.Directory]::CreateDirectory((Join-Path $output 'mods')).FullName
    foreach ($test in $tests) {
        $guestSdk = Join-Path $sdk $test
        & dotnet build "$PSScriptRoot/Guest/RewardGuest.csproj" @common --artifacts-path $guestSdk "-p:RewardCase=$test" *> "$output/$test-build.log"
        if ($LASTEXITCODE -ne 0) { throw "Reward guest build failed. See $output/$test-build.log." }
        foreach ($framework in $frameworks) {
            $stage = [IO.Directory]::CreateDirectory((Join-Path $fixtures "$framework/$test")).FullName
            Copy-Item -LiteralPath "$guestSdk/bin/RewardGuest/release_$framework/RewardGuest.dll" -Destination $stage
        }
    }
    # Record count, two (quest ID, reward) little-endian UInt16 pairs, then a marker.
    [IO.File]::WriteAllBytes("$fixtures/net10.0/rewards.bin", [byte[]](2, 0x71, 2, 5, 0, 0x9A, 3, 11, 0, 0xA5))
    [IO.File]::WriteAllBytes("$fixtures/net11.0/rewards.bin", [byte[]](2, 0x71, 2, 9, 0, 0x9A, 3, 17, 0, 0xA5))
}

if (!$Player) {
    if ($PublishNative) {
        $playerOutput = Join-Path $output 'player'
        & dotnet publish "$PSScriptRoot/MemoryRewardGame.csproj" @common --artifacts-path $sdk -r win-x64 -p:PublishAot=true -o $playerOutput *> "$output/player-publish.log"
        if ($LASTEXITCODE -ne 0) { throw "NativeAOT publish failed. See $output/player-publish.log." }
        $Player = Join-Path $playerOutput 'MemoryRewardGame.exe'
    } else {
        & dotnet build "$PSScriptRoot/MemoryRewardGame.csproj" @common --artifacts-path $sdk *> "$output/player-build.log"
        if ($LASTEXITCODE -ne 0) { throw "Game build failed. See $output/player-build.log." }
        $Player = Join-Path $sdk 'bin/MemoryRewardGame/release/MemoryRewardGame.dll'
    }
}
$playerPath = (Resolve-Path -LiteralPath $Player).Path
$managed = [IO.Path]::GetExtension($playerPath) -eq '.dll'
$identity = if ($managed) { & dotnet $playerPath --player-info } else { & $playerPath --player-info }
if ($LASTEXITCODE -ne 0 -or !$identity) { throw "The player did not report its runtime identity: $playerPath." }
$report = [ordered]@{
    package = $ModPackageVersion
    player = $playerPath
    playerSha256 = (Get-FileHash -LiteralPath $playerPath).Hash
    playerInfo = $identity
    expectedBaselineFailure = [bool]$ExpectBaselineFailure
    fixtures = [ordered]@{}
    cases = [ordered]@{}
}
if ($managed) {
    $backend = Join-Path (Split-Path $playerPath) 'WindEngine.Mod.DotNet.dll'
    $report.backendSha256 = (Get-FileHash -LiteralPath $backend).Hash
} else {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($playerPath))
    try {
        $report.machine = '{0:X4}' -f [uint16]$pe.PEHeaders.CoffHeader.Machine
        $report.cliHeaderRva = $pe.PEHeaders.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
        if ($report.machine -ne '8664' -or $report.cliHeaderRva -ne 0 -or $pe.PEHeaders.CorHeader) {
            throw "Expected a native x64 PE. Found machine $($report.machine), CLI header RVA $($report.cliHeaderRva)."
        }
        if ($identity -cnotmatch '^X64 False .+$') {
            throw "Expected an x64 player with dynamic code disabled. Found $identity."
        }
    } finally {
        $pe.Dispose()
    }
}
foreach ($framework in $frameworks) {
    $report.fixtures[$framework] = [ordered]@{
        tableSha256 = (Get-FileHash -LiteralPath "$fixtures/$framework/rewards.bin").Hash
    }
    foreach ($test in $tests) {
        $report.fixtures[$framework][$test] = (Get-FileHash -LiteralPath "$fixtures/$framework/$test/RewardGuest.dll").Hash
    }
}

$unsupported = @{
    cast = 'VmFaultException:.*unavailable framework call.*MemoryMarshal::Cast<System\.Byte,System\.UInt16>'
    memory = 'VmFaultException: Unsupported mod call.*MemoryExtensions::AsMemory<System\.Int32>'
}
foreach ($test in $tests) {
    $log = Join-Path $output "$test.log"
    if ($managed) {
        & dotnet $playerPath $test $fixtures *> $log
    } else {
        & $playerPath $test $fixtures *> $log
    }
    $code = $LASTEXITCODE
    $lines = Get-Content -LiteralPath $log
    $fault = $lines | Where-Object { $_ -match $unsupported[$test] } | Select-Object -First 1
    $passed = if ($ExpectBaselineFailure) {
        $code -eq 1 -and $fault -and $lines -match 'Frame 1 \(install net10\.0 and queue shrine reward\) failed'
    } else {
        $code -eq 0 -and ($lines -match '^Frame [0-9]+:').Count -eq 19 -and
            $lines -ccontains "PASS ${test}: 19 game frames, net10.0 -> net11.0 -> net10.0 -> unload."
    }
    $report.cases[$test] = [ordered]@{ exitCode = $code; matched = [bool]$passed; unsupportedCall = $fault; log = $log }
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$output/results.json"
$failures = @($report.cases.Keys | Where-Object { !$report.cases[$_].matched })
if ($failures.Count) {
    throw "Gameplay replay differed for $($failures -join ', '). See $output/results.json and the case logs."
}
if ($ExpectBaselineFailure) {
    Write-Output "The frozen backend failed at the expected API in each game. See $output/results.json."
} else {
    Write-Output "Both game replays matched all 19 expected frames. See $output/results.json."
}
