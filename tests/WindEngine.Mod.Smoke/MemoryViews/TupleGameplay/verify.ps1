#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $PackageSource,
    [string] $OriginalFixtures,
    [string] $FrozenPlayer,
    [string] $X86DotNet,
    [string] $CandidateManifest,
    [string] $CandidatePackageSource,
    [string[]] $X64Contracts,
    [string[]] $X86Contracts,
    [switch] $BaselineOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) {
    $replayDirectory = if ($CandidateManifest) { 'gameplay-candidate' } else { 'gameplay' }
    $OutputDirectory = Join-Path $repo "artifacts/mod-tuple-layouts/$replayDirectory"
}
if (!$PackageSource) { $PackageSource = Join-Path $repo 'artifacts/packages' }
if (!$OriginalFixtures) { $OriginalFixtures = Join-Path $repo 'artifacts/managed-memory-game/frozen-managed/mods' }
if (!$FrozenPlayer) {
    $FrozenPlayer = Join-Path $repo 'artifacts/mod-memory-views/fixed/native-win-x64/player/MemoryRewardGame.exe'
}
$programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
if (!$X86DotNet -and $programFilesX86) {
    $installed = Join-Path $programFilesX86 'dotnet/dotnet.exe'
    if (Test-Path -LiteralPath $installed) { $X86DotNet = $installed }
}
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$source = (Resolve-Path -LiteralPath $PackageSource).Path
$original = (Resolve-Path -LiteralPath $OriginalFixtures).Path
$native = (Resolve-Path -LiteralPath $FrozenPlayer).Path
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$mods = Join-Path $output 'mods'
if ($mods -eq $original) { throw 'Choose an output directory separate from the original mods.' }
$game = Join-Path $PSScriptRoot '../Gameplay/MemoryRewardGame.csproj'
$manifest = Join-Path $repo 'artifacts/mod-channels/package.json'

function Get-Digest([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Build-Replay([string] $Project, [string] $Sdk, [string[]] $Properties) {
    $log = Join-Path $output "$Sdk-build.log"
    & $dotnet build $Project -c Release --nologo -v:q --artifacts-path "$output/$Sdk" @Properties *> $log
    if ($LASTEXITCODE -ne 0) { throw "Build failed. See $log." }
}

function Build-PinnedPlayer([string] $Manifest, [string] $Feed, [string] $Sdk) {
    $release = Get-Content -LiteralPath $Manifest -Raw | ConvertFrom-Json
    $packages = [ordered]@{}
    foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.DotNet') {
        $package = $release.packages | Where-Object id -eq $id
        $digest = Get-Digest (Join-Path $Feed $package.file)
        if ($digest -cne $package.sha256) { throw "Wrong SHA-256 for $($package.file)." }
        $packages[$id] = $digest
    }
    Build-Replay $game $Sdk @("-p:ModPackageVersion=$($release.version)", "-p:RestoreAdditionalProjectSources=$Feed")
    $player = "$output/$Sdk/bin/MemoryRewardGame/release/MemoryRewardGame.dll"
    $backend = Get-Digest (Join-Path (Split-Path $player) 'WindEngine.Mod.DotNet.dll')
    $plugin = $release.packages | Where-Object id -eq 'WindEngine.Mod.DotNet'
    $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $Feed $plugin.file))
    try {
        $image = $archive.GetEntry('lib/net10.0/WindEngine.Mod.DotNet.dll').Open()
        try { $packageBackend = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($image)) }
        finally { $image.Dispose() }
    } finally {
        $archive.Dispose()
    }
    if ($backend -cne $packageBackend) { throw "The $Sdk build did not load the pinned backend DLL." }
    [ordered]@{
        version = $release.version
        manifestSha256 = Get-Digest $Manifest
        packages = $packages
        backendSha256 = $backend
        player = $player
    }
}

function Invoke-Replay([string] $Executable, [string[]] $Arguments, [string] $Name) {
    $stdout = Join-Path $output "$Name.stdout.txt"
    $stderr = Join-Path $output "$Name.stderr.txt"
    & $Executable @Arguments 1> $stdout 2> $stderr
    [ordered]@{ exitCode = $LASTEXITCODE; stdout = $stdout; stderr = $stderr }
}

function Get-PlayerInfo([string] $Executable, [string[]] $Arguments, [string] $Name) {
    $run = Invoke-Replay $Executable $Arguments "$Name-info"
    if ($run.exitCode -ne 0) { throw "The player did not report its identity. See $($run.stderr)." }
    (Get-Content -LiteralPath $run.stdout -Raw).Trim()
}

Build-Replay "$PSScriptRoot/Guest/TupleRewards.csproj" 'guest-sdk'
Build-Replay "$PSScriptRoot/Oracle/TupleRewardOracle.csproj" 'oracle-sdk'
$frozen = Build-PinnedPlayer $manifest $source 'frozen-sdk'
$report = [ordered]@{
    frozenVersion = $frozen.version
    frozenManifestSha256 = $frozen.manifestSha256
    packages = $frozen.packages
    fixtures = [ordered]@{}
    frozen = [ordered]@{}
    clr = [ordered]@{}
    source = [ordered]@{}
}
$frozenGame = $frozen.player

foreach ($framework in 'net10.0', 'net11.0') {
    $stage = [IO.Directory]::CreateDirectory("$mods/$framework/cast").FullName
    Copy-Item -LiteralPath "$output/guest-sdk/bin/TupleRewards/release_$framework/RewardGuest.dll" -Destination $stage
    Copy-Item -LiteralPath "$original/$framework/rewards.bin" -Destination "$mods/$framework"
    $report.fixtures[$framework] = [ordered]@{
        guestSha256 = Get-Digest "$stage/RewardGuest.dll"
        originalGuestSha256 = Get-Digest "$original/$framework/cast/RewardGuest.dll"
        rewardTableSha256 = Get-Digest "$mods/$framework/rewards.bin"
    }
}

$failures = [Collections.Generic.List[string]]::new()
$nativeIdentity = Get-PlayerInfo $native @('--player-info') 'published'
$pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($native))
try {
    if ($pe.PEHeaders.CoffHeader.Machine -ne 'Amd64' -or $pe.PEHeaders.CorHeader -or $nativeIdentity -cnotmatch '^X64 False ') {
        throw "Expected the existing x64 NativeAOT game. Found $nativeIdentity."
    }
} finally {
    $pe.Dispose()
}
$frozenIdentity = Get-PlayerInfo $dotnet @($frozenGame, '--player-info') 'frozen'
if ($frozenIdentity -cnotmatch "^X64 True $([regex]::Escape($frozen.version))(\+|$)") {
    throw "The managed predecessor reported $frozenIdentity."
}
$pass = 'PASS cast: 19 game frames, net10.0 -> net11.0 -> net10.0 -> unload.'
foreach ($player in @(
    @{ name = 'published'; exe = $native; args = @(); identity = $nativeIdentity; image = $native }
    @{ name = 'frozen'; exe = $dotnet; args = @($frozenGame); identity = $frozenIdentity; image = $frozenGame }
)) {
    $control = Invoke-Replay $player.exe ($player.args + @('cast', $original)) "$($player.name)-control"
    $run = Invoke-Replay $player.exe ($player.args + @('cast', $mods)) "$($player.name)-tuples"
    $errors = @(Get-Content -LiteralPath $run.stderr)
    $fault = $errors | Where-Object {
        $_ -cmatch 'VmFaultException: No managed storage layout for ''System\.ValueTuple\x603<System\.Byte,System\.Int64,System\.Byte>'''
    } | Select-Object -First 1
    $controlPassed = $control.exitCode -eq 0 -and (Get-Content -LiteralPath $control.stdout) -ccontains $pass
    $matched = $run.exitCode -eq 1 -and $fault -and ($errors -cmatch 'Frame 1 \(install net10\.0 and queue shrine reward\) failed') -and
        ($errors -cmatch 'Mod hook ''MemoryRewardGame:rewards\.cast''')
    $report.frozen[$player.name] = [ordered]@{
        player = $player.image
        playerSha256 = Get-Digest $player.image
        identity = $player.identity
        controlPassed = [bool]$controlPassed
        control = $control
        matched = [bool]$matched
        fault = $fault
        replay = $run
    }
    if (!$controlPassed -or !$matched) { $failures.Add("$($player.name) baseline") }
}
$report.frozen.frozen.backendSha256 = $frozen.backendSha256

$sourceGame = "$output/source-sdk/bin/MemoryRewardGame/release/MemoryRewardGame.dll"
$label = 'source'
$candidate = $null
if (!$BaselineOnly) {
    if ($CandidateManifest) {
        $label = 'candidate'
        $feed = if ($CandidatePackageSource) { (Resolve-Path -LiteralPath $CandidatePackageSource).Path } else { $source }
        $candidate = Build-PinnedPlayer (Resolve-Path -LiteralPath $CandidateManifest).Path $feed 'candidate-sdk'
        $sourceGame = $candidate.player
        $report.candidatePackage = $candidate
        $report.candidate = [ordered]@{}
    } else {
        Build-Replay $game 'source-sdk'
    }
}
foreach ($runtime in @(
    @{ arch = 'X64'; exe = $dotnet; contracts = $X64Contracts }
    @{ arch = 'X86'; exe = $X86DotNet; contracts = $X86Contracts }
)) {
    if ($runtime.contracts -and !$runtime.exe) { throw "A $($runtime.arch) .NET host is required to run the supplied manifests." }
    if (!$runtime.exe) { continue }
    $arch = $runtime.arch
    $score = 0
    $comparison = [Collections.Generic.List[object]]::new()
    $report.clr[$arch] = [ordered]@{}
    foreach ($phase in @(
        @{ name = 'first'; framework = 'net10.0'; major = 10; frames = 7 }
        @{ name = 'replacement'; framework = 'net11.0'; major = 11; frames = 5 }
        @{ name = 'reinstalled'; framework = 'net10.0'; major = 10; frames = 7 }
    )) {
        $framework = $phase.framework
        $oracle = "$output/oracle-sdk/bin/TupleRewardOracle/release_$framework/TupleRewardOracle.dll"
        $run = Invoke-Replay $runtime.exe @($oracle, $phase.name, "$mods/$framework") "clr-$arch-$($phase.name)"
        $lines = @(Get-Content -LiteralPath $run.stdout)
        $report.clr[$arch][$phase.name] = [ordered]@{
            framework = $framework
            guestSha256 = $report.fixtures[$framework].guestSha256
            runtime = $lines | Select-Object -First 1
            replay = $run
        }
        if ($run.exitCode -ne 0 -or $lines.Count -ne $phase.frames + 1 -or
            $lines[0] -cnotmatch "^$arch \.NET $($phase.major)\.") {
            $failures.Add("CLR $arch $($phase.name)")
            continue
        }
        foreach ($line in $lines[1..($lines.Count - 1)]) {
            if ($line -cnotmatch '^Frame ([0-9]+): reward=([0-9]+), hook=(True|False)$') {
                $failures.Add("CLR $arch frame format")
                continue
            }
            $score += [int]$Matches[2]
            $comparison.Add([ordered]@{ frame = [int]$Matches[1]; reward = [int]$Matches[2]; score = $score; hook = $Matches[3] })
        }
    }
    $report.clr[$arch].frames = $comparison
    if ($BaselineOnly) { continue }

    $identity = Get-PlayerInfo $runtime.exe @($sourceGame, '--player-info') "$label-$arch"
    $run = Invoke-Replay $runtime.exe @($sourceGame, 'cast', $mods) "$label-$arch-tuples"
    $lines = @(Get-Content -LiteralPath $run.stdout)
    $gameFrames = @($lines | Where-Object { $_ -cmatch '^Frame [0-9]+:' })
    $matched = $identity -cmatch "^$arch True " -and $run.exitCode -eq 0 -and $lines -ccontains $pass -and
        $gameFrames.Count -eq 19 -and $comparison.Count -eq 19
    if ($candidate -and $identity -cnotmatch "^$arch True $([regex]::Escape($candidate.version))(\+|$)") { $matched = $false }
    if ($matched) {
        for ($index = 0; $index -lt $gameFrames.Count; $index++) {
            $frame = $comparison[$index]
            $matched = $matched -and $frame.frame -eq ($index + 1) -and
                $gameFrames[$index] -cmatch "^Frame $($frame.frame): .+, score=$($frame.score), hook=$($frame.hook)$"
        }
    }
    $current = [ordered]@{
        player = $sourceGame
        playerSha256 = Get-Digest $sourceGame
        backendSha256 = Get-Digest (Join-Path (Split-Path $sourceGame) 'WindEngine.Mod.DotNet.dll')
        identity = $identity
        matchedClrAndFramebuffer = [bool]$matched
        replay = $run
        originalFixtures = [ordered]@{}
        contracts = @()
    }
    $report[$label][$arch] = $current
    if (!$matched) { $failures.Add("$label $arch gameplay") }
    foreach ($test in 'cast', 'memory') {
        $control = Invoke-Replay $runtime.exe @($sourceGame, $test, $original) "$label-$arch-original-$test"
        $control.matched = $control.exitCode -eq 0 -and (Get-Content -LiteralPath $control.stdout) -ccontains $pass.Replace('cast:', ($test + ':'))
        $current.originalFixtures[$test] = $control
        if (!$control.matched) { $failures.Add("$label $arch original $test") }
    }
    for ($index = 0; $index -lt $runtime.contracts.Count; $index++) {
        $cases = (Resolve-Path -LiteralPath $runtime.contracts[$index]).Path
        $count = @(Get-Content -LiteralPath $cases | Where-Object { ![string]::IsNullOrWhiteSpace($_) }).Count
        $contracts = Invoke-Replay $runtime.exe @($sourceGame, '--replay-cases', $cases) "$label-$arch-contracts-$index"
        $contracts.manifest = $cases
        $contracts.manifestSha256 = Get-Digest $cases
        $contracts.caseCount = $count
        $contracts.matched = $count -gt 0 -and $contracts.exitCode -eq 0 -and
            (Get-Content -LiteralPath $contracts.stdout) -ccontains "PASS $count staged cases matched desktop CLR stdout."
        $current.contracts += $contracts
        if (!$contracts.matched) { $failures.Add("$label $arch manifest $cases") }
    }
}

$report | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath "$output/results.json"
if ($failures.Count) { throw "Replay failed for $($failures -join ', '). See $output/results.json." }
Write-Output "Tuple reward replay evidence is in $output/results.json."
