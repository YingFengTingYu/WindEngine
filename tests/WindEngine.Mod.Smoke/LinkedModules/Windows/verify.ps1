#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $SdkManifest,
    [ValidateSet('win-x64', 'win-x86')][string] $RuntimeIdentifier = 'win-x64',
    [string] $OutputDirectory,
    [string] $PackageSource,
    [string] $CoinMods,
    [switch] $CheckRejectedReloads,
    [string] $RewardMods,
    [ValidateNotNullOrEmpty()][string[]] $TupleCases,
    [string[]] $AdditionalCases,
    [string] $WideLayoutFixture,
    [string] $ExistingPlayer,
    [switch] $Managed,
    [switch] $CheckJavaScriptReload
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($CheckJavaScriptReload) { $CheckRejectedReloads = $true }
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
$modArtifacts = Join-Path $repo 'artifacts/mod-linked-modules'
if (!$OutputDirectory) {
    $target = if ($Managed) { 'managed' } else { $RuntimeIdentifier }
    $OutputDirectory = Join-Path $modArtifacts "windows/$target"
}
if (!$PackageSource) { $PackageSource = Join-Path $repo 'artifacts/packages' }
if (!$CoinMods) { $CoinMods = Join-Path $modArtifacts 'coins/mods' }
if (!$RewardMods) { $RewardMods = Join-Path $modArtifacts 'gameplay-managed/mods' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$coinRoot = (Resolve-Path -LiteralPath $CoinMods).Path
$rewardRoot = (Resolve-Path -LiteralPath $RewardMods).Path
$feed = (Resolve-Path -LiteralPath $PackageSource).Path
$sdkManifestPath = (Resolve-Path -LiteralPath $SdkManifest).Path
$release = Get-Content -LiteralPath $sdkManifestPath -Raw | ConvertFrom-Json
$version = $release.version
$arch = $RuntimeIdentifier.Substring(4)
$archLabel = $arch.ToUpperInvariant()

$packages = [ordered]@{}
foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.Build', 'WindEngine.Mod.DotNet', 'WindEngine.Mod.JavaScript', 'WindEngine.Mod.Lua') {
    $package = $release.packages | Where-Object id -CEQ $id
    if (!$package.file) { throw "Missing $id in $sdkManifestPath." }
    $archive = Join-Path $feed $package.file
    $digest = (Get-FileHash -LiteralPath $archive).Hash
    if ($digest -cne $package.sha256) { throw "Wrong SHA-256 for $archive." }
    $packages[$id] = $digest
}

$fixtures = [ordered]@{}
foreach ($framework in 'net10.0', 'net11.0') {
    $fixtures[$framework] = [ordered]@{
        coinManifestSha256 = (Get-FileHash -LiteralPath "$coinRoot/$framework/CoinAwards.dll").Hash
        coinModuleSha256 = (Get-FileHash -LiteralPath "$coinRoot/$framework/CoinAwardRules.netmodule").Hash
        rewardManifestSha256 = (Get-FileHash -LiteralPath "$rewardRoot/$framework/cast/RewardGuest.dll").Hash
        rewardModuleSha256 = (Get-FileHash -LiteralPath "$rewardRoot/$framework/cast/TupleRewards.netmodule").Hash
        rewardTableSha256 = (Get-FileHash -LiteralPath "$rewardRoot/$framework/rewards.bin").Hash
    }
    if ($CheckRejectedReloads) {
        $fixtures[$framework].rejectedManifestSha256 = (Get-FileHash -LiteralPath "$coinRoot/rejected/$framework/CoinAwards.dll").Hash
    }
}
$defaultTupleCases = !$TupleCases
if ($defaultTupleCases) {
    $tupleRoot = Join-Path $repo 'artifacts/mod-tuple-layouts'
    $TupleCases = @(
        "$tupleRoot/player-$arch/cases.tsv"
        "$tupleRoot/semantics/final-frozen/player/cases.tsv"
        "$tupleRoot/extensions/player/cases.tsv"
        "$tupleRoot/callbacks/boxed-final/player/cases.tsv"
    )
}
$caseLists = @(
    foreach ($manifest in $TupleCases + $AdditionalCases) {
        if ($manifest) { (Resolve-Path -LiteralPath $manifest).Path }
    }
)
. (Join-Path $PSScriptRoot '../../Web/RuntimeOperations/case-list.ps1')
. (Join-Path $PSScriptRoot '../CoinGame/read-replay.ps1')

$timer = [Diagnostics.Stopwatch]::StartNew()
if ($ExistingPlayer) {
    $player = (Resolve-Path -LiteralPath $ExistingPlayer).Path
} else {
    $project = Join-Path $repo 'samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj'
    $properties = @('-p:IncludeLinkedModuleReplay=true', "-p:WindEngineVersion=$version", "-p:RestoreAdditionalProjectSources=$feed")
    if ($Managed) {
        $buildLog = Join-Path $output 'build.log'
        dotnet build $project -c Release --artifacts-path "$output/sdk" --nologo -v:minimal @properties *> $buildLog
        if ($LASTEXITCODE) { throw "Managed build failed. See $buildLog." }
        $player = Join-Path $output 'sdk/bin/Hello.Mod.Game/release/Hello.Mod.Game.dll'
    } else {
        $publish = Join-Path $output 'player'
        $buildLog = Join-Path $output 'publish.log'
        dotnet publish $project -c Release -r $RuntimeIdentifier --artifacts-path "$output/sdk" -o $publish --nologo -v:minimal -p:PublishAot=true @properties *> $buildLog
        if ($LASTEXITCODE) { throw "NativeAOT publish failed for $RuntimeIdentifier. See $buildLog." }
        $player = Join-Path $publish 'Hello.Mod.Game.exe'
    }
}
$buildSeconds = [Math]::Round($timer.Elapsed.TotalSeconds, 1)

function Invoke-Player([string] $Label, [string[]] $Arguments) {
    $stdout = Join-Path $output "$Label.stdout.log"
    $stderr = Join-Path $output "$Label.stderr.log"
    $start = $timer.Elapsed
    if ($Managed) { dotnet $player @Arguments 1> $stdout 2> $stderr }
    else { & $player @Arguments 1> $stdout 2> $stderr }
    [ordered]@{ exitCode = $LASTEXITCODE; stdout = $stdout; stderr = $stderr; seconds = [Math]::Round(($timer.Elapsed - $start).TotalSeconds, 2) }
}

if (!$Managed) {
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($player))
    try {
        $machine = '{0:X4}' -f [uint16]$pe.PEHeaders.CoffHeader.Machine
        $cliHeader = $pe.PEHeaders.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
    } finally { $pe.Dispose() }
    $expectedMachine = if ($arch -eq 'x64') { '8664' } else { '014C' }
    if ($machine -ne $expectedMachine -or $cliHeader -ne 0) {
        throw "Expected a native $archLabel PE, found machine $machine and CLI header RVA $cliHeader."
    }
}

$info = Invoke-Player 'player-info' @('--linked-player-info')
$identity = @(Get-Content -LiteralPath $info.stdout)
if ($info.exitCode -ne 0 -or $identity.Count -ne 5 -or $identity[0] -cne "$archLabel $([bool]$Managed)") {
    throw "Unexpected player architecture or dynamic-code support. See $($info.stdout) and $($info.stderr)."
}
foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.DotNet', 'WindEngine.Mod.JavaScript', 'WindEngine.Mod.Lua') {
    if (!($identity -cmatch "^$([regex]::Escape($id)) $([regex]::Escape($version))(\+|$)")) {
        throw "Expected $id from SDK $version. See $($info.stdout)."
    }
}

$report = [ordered]@{
    runtimeIdentifier = $RuntimeIdentifier
    sdkVersion = $version
    sdkManifest = $sdkManifestPath
    sdkManifestSha256 = (Get-FileHash -LiteralPath $sdkManifestPath).Hash
    packages = $packages
    coinMods = $coinRoot
    rewardMods = $rewardRoot
    fixtures = $fixtures
    player = $player
    playerSha256 = (Get-FileHash -LiteralPath $player).Hash
    playerBytes = (Get-Item -LiteralPath $player).Length
    playerIdentity = $identity
    coins = [ordered]@{}
}
if (!$ExistingPlayer) {
    . (Join-Path $PSScriptRoot '../verify-restored-packages.ps1')
    $assetsFiles = @("$output/sdk/obj/Hello.Mod.Game/project.assets.json", "$output/sdk/obj/Gameplay/project.assets.json")
    $report.restoredPackages = Get-VerifiedModPackageHashes $assetsFiles $version $packages
}
if ($Managed) {
    $report.buildSeconds = $buildSeconds
    $report.managedAssemblies = [ordered]@{}
    foreach ($package in $release.packages | Where-Object { $_.id -in $packages.Keys -and $_.id -ne 'WindEngine.Mod.Build' }) {
        $dll = "$($package.id).dll"
        $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed $package.file))
        try {
            $stream = $archive.GetEntry("lib/net10.0/$dll").Open()
            try { $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
        } finally { $archive.Dispose() }
        $actual = (Get-FileHash -LiteralPath (Join-Path (Split-Path -Parent $player) $dll)).Hash
        if ($actual -cne $expected) { throw "Managed player DLL differs from $($package.file): $dll." }
        $report.managedAssemblies[$package.id] = $actual
    }
} else {
    $report.machine = $machine
    $report.cliHeaderRva = $cliHeader
    $report.publishSeconds = $buildSeconds
}
if ($CheckJavaScriptReload) {
    $replacementScript = Join-Path (Split-Path -Parent $player) 'mods/round-v2.js'
    $report.javascriptReplacementSha256 = (Get-FileHash -LiteralPath $replacementScript).Hash
}
function Invoke-CoinGame([string] $Framework, [switch] $Recovery) {
    $arguments = @('--linked-coins', $coinRoot, $Framework)
    $label = "coins-$Framework"
    if ($Recovery) {
        $arguments += '--check-rejected-reloads'
        if ($CheckJavaScriptReload) { $arguments += $replacementScript }
        $label += '-recovery'
    }
    $run = Invoke-Player $label $arguments
    $replay = Read-CoinGameReplay @(Get-Content -LiteralPath $run.stdout) $Framework -CheckRejectedReloads:$Recovery `
        -CheckJavaScriptReload:($Recovery -and $CheckJavaScriptReload)
    $replay.matched = $run.exitCode -eq 0 -and $replay.matched
    return $run + $replay
}
if ($CheckRejectedReloads) { $report.rejectedReloads = [ordered]@{} }
foreach ($framework in 'net10.0', 'net11.0') {
    $report.coins[$framework] = Invoke-CoinGame $framework
    if ($CheckRejectedReloads) { $report.rejectedReloads[$framework] = Invoke-CoinGame $framework -Recovery }
}
$rewards = Invoke-Player 'rewards' @('--linked-rewards', $rewardRoot)
$lines = @(Get-Content -LiteralPath $rewards.stdout)
$rewards.frames = @($lines -cmatch '^Frame \d+:')
$rewards.matched = $rewards.exitCode -eq 0 -and $rewards.frames.Count -eq 19 -and
    $lines -ccontains 'PASS cast: 19 game frames, net10.0 -> net11.0 -> net10.0 -> unload.'
$report.rewards = $rewards

$report.contracts = @(
    for ($index = 0; $index -lt $caseLists.Count; $index++) {
        $cases = $caseLists[$index]
        $manifestHash = (Get-FileHash -LiteralPath $cases).Hash
        $count = @(Get-Content -LiteralPath $cases | Where-Object { ![string]::IsNullOrWhiteSpace($_) }).Count
        $additional = $index -ge $TupleCases.Count
        $inputs = if ($additional) { @(Read-ContractCaseList $cases) }
        $run = Invoke-Player "contracts-$index" @('--replay-cases', $cases)
        $run.manifest = $cases
        $run.manifestSha256 = $manifestHash
        $run.caseCount = $count
        $run.matched = $run.exitCode -eq 0 -and $count -gt 0 -and
            (Get-Content -LiteralPath $run.stdout) -ccontains "PASS $count staged cases matched desktop CLR stdout." -and
            (Get-FileHash -LiteralPath $cases).Hash -ceq $manifestHash
        if ($additional) {
            $run.inputs = @($inputs)
            $replayedInputs = @(Read-ContractCaseList $cases)
            $run.matched = $run.matched -and ($run.inputs | ConvertTo-Json -Depth 6 -Compress) -ceq
                ($replayedInputs | ConvertTo-Json -Depth 6 -Compress)
            $stdout = @(Get-Content -LiteralPath $run.stdout)
            foreach ($caseInput in $inputs | Where-Object { $_.frameworkLibrary }) {
                $guestHash = $caseInput.packageFiles[0].sha256
                $line = "PASS $($caseInput.name) mode=framework-il guest=$guestHash adapter=$($caseInput.adapter.sha256) gameLibrary=$($caseInput.frameworkLibrary.sha256)"
                $run.matched = $run.matched -and $stdout -ccontains $line
            }
        }
        $run
    }
)
$report.tupleCases = ($report.contracts | Select-Object -First $TupleCases.Count |
    ForEach-Object { $_.caseCount } | Measure-Object -Sum).Sum
if ($WideLayoutFixture) {
    $layoutGuest = (Resolve-Path -LiteralPath "$WideLayoutFixture/TupleLayout.dll").Path
    $layoutAdapter = (Resolve-Path -LiteralPath "$WideLayoutFixture/WideTupleLayout.Adapter.dll").Path
    $nativeLayout = Invoke-Player 'native-wide-layout' @('--native-wide-layout')
    $observations = @(Get-Content -LiteralPath $nativeLayout.stdout)
    if ($nativeLayout.exitCode -or $observations.Count -ne 14 -or ($observations[5..8] -join ' ') -cne '33 126 1 128') {
        throw "The compiled wide layout probe returned unexpected output. See $($nativeLayout.stdout)."
    }
    $layoutCases = Join-Path $output 'wide-layout.tsv'
    "WideTupleLayout/Observe`t$layoutGuest`t$layoutAdapter`tdefault`t$($nativeLayout.stdout)" | Set-Content -LiteralPath $layoutCases
    $interpreted = Invoke-Player 'interpreted-wide-layout' @('--replay-cases', $layoutCases)
    $report.wideLayout = [ordered]@{
        observations = $observations; guestSha256 = (Get-FileHash $layoutGuest).Hash; adapterSha256 = (Get-FileHash $layoutAdapter).Hash
        matched = $interpreted.exitCode -eq 0 -and (Get-Content $interpreted.stdout) -ccontains 'PASS 1 staged cases matched desktop CLR stdout.'
    }
}
$report.totalSeconds = [Math]::Round($timer.Elapsed.TotalSeconds, 1)
$report.passed = (!$WideLayoutFixture -or $report.wideLayout.matched) -and (!$defaultTupleCases -or $report.tupleCases -eq 210) -and $rewards.matched -and
    (!$CheckRejectedReloads -or !($report.rejectedReloads.Values | Where-Object { !$_.matched })) -and
    !($report.coins.Values | Where-Object { !$_.matched }) -and !($report.contracts | Where-Object { !$_.matched })
$receipt = Join-Path $output 'results.json'
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $receipt
if (!$report.passed) { throw "A $RuntimeIdentifier replay failed. See $receipt." }
$mode = if ($Managed) { 'managed' } else { 'NativeAOT' }
Write-Output "PASS $RuntimeIdentifier $mode gameplay and contracts. See $receipt."
