#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $FixturesDirectory,
    [string] $Player,
    [string[]] $AdditionalCases
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/gameplay' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$frameworks = 'net10.0', 'net11.0'
$common = @('-c', 'Release', '--nologo', '-v:q')

if ($FixturesDirectory) {
    $mods = (Resolve-Path -LiteralPath $FixturesDirectory).Path
} else {
    $mods = Join-Path $output 'mods'
    $moduleSdk = Join-Path $output 'module-sdk'
    $manifestSdk = Join-Path $output 'manifest-sdk'
    dotnet build "$PSScriptRoot/Module/TupleRewardsModule.csproj" @common --artifacts-path $moduleSdk *> "$output/module-build.log"
    if ($LASTEXITCODE) { throw "The reward module did not build. See $output/module-build.log." }
    foreach ($framework in $frameworks) {
        $module = "$moduleSdk/bin/TupleRewardsModule/release_$framework/TupleRewards.netmodule"
        dotnet build "$PSScriptRoot/Manifest/RewardGuest.csproj" @common -f $framework --artifacts-path $manifestSdk "-p:RewardModulePath=$module" *> "$output/$framework-link.log"
        if ($LASTEXITCODE) { throw "The reward manifest did not link. See $output/$framework-link.log." }
        $stage = [IO.Directory]::CreateDirectory("$mods/$framework/cast").FullName
        $linked = "$manifestSdk/bin/RewardGuest/release_$framework"
        Copy-Item -LiteralPath "$linked/RewardGuest.dll", "$linked/TupleRewards.netmodule" -Destination $stage
    }
    # These are the original cast game's two reward tables.
    [IO.File]::WriteAllBytes("$mods/net10.0/rewards.bin", [byte[]](2, 0x71, 2, 5, 0, 0x9A, 3, 11, 0, 0xA5))
    [IO.File]::WriteAllBytes("$mods/net11.0/rewards.bin", [byte[]](2, 0x71, 2, 9, 0, 0x9A, 3, 17, 0, 0xA5))
}

$fixtures = [ordered]@{}
foreach ($framework in $frameworks) {
    $manifestPath = "$mods/$framework/cast/RewardGuest.dll"
    $modulePath = "$mods/$framework/cast/TupleRewards.netmodule"
    $moduleHash = (Get-FileHash -LiteralPath $modulePath -Algorithm SHA1).Hash
    $manifest = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($manifestPath))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($manifest)
        if (!$metadata.IsAssembly -or $metadata.GetAssemblyDefinition().HashAlgorithm -ne 'Sha1' -or
            $metadata.AssemblyFiles.Count -ne 1) {
            throw "Expected a single linked-module row in $manifestPath."
        }
        $file = $metadata.GetAssemblyFile(@($metadata.AssemblyFiles)[0])
        if (!$file.ContainsMetadata -or $metadata.GetString($file.Name) -cne 'TupleRewards.netmodule' -or
            [Convert]::ToHexString($metadata.GetBlobBytes($file.HashValue)) -cne $moduleHash) {
            throw "The manifest did not link the staged reward module at $modulePath."
        }
    } finally { $manifest.Dispose() }
    $module = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($modulePath))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($module)
        $callbacks = @(
            foreach ($handle in $metadata.TypeDefinitions) {
                $type = $metadata.GetTypeDefinition($handle)
                if ($metadata.GetString($type.Name) -cne 'TupleRewards') { continue }
                foreach ($method in $type.GetMethods()) {
                    $metadata.GetString($metadata.GetMethodDefinition($method).Name)
                }
            }
        )
        if ($metadata.IsAssembly -or $callbacks -cnotcontains 'OnReward') {
            throw "Expected the reward callback in the netmodule at $modulePath."
        }
    } finally { $module.Dispose() }
    $fixtures[$framework] = [ordered]@{
        manifestSha256 = (Get-FileHash -LiteralPath $manifestPath).Hash
        moduleSha1 = $moduleHash
        moduleSha256 = (Get-FileHash -LiteralPath $modulePath).Hash
        tableSha256 = (Get-FileHash -LiteralPath "$mods/$framework/rewards.bin").Hash
    }
}

if (!$Player) {
    $sdk = Join-Path $output 'player-sdk'
    dotnet build "$PSScriptRoot/../../MemoryViews/Gameplay/MemoryRewardGame.csproj" @common --artifacts-path $sdk *> "$output/player-build.log"
    if ($LASTEXITCODE) { throw "The game did not build. See $output/player-build.log." }
    $Player = "$sdk/bin/MemoryRewardGame/release/MemoryRewardGame.dll"
}
$playerPath = (Resolve-Path -LiteralPath $Player).Path
$managed = [IO.Path]::GetExtension($playerPath) -eq '.dll'
$exe = if ($managed) { 'dotnet' } else { $playerPath }
[string[]] $prefix = @(if ($managed) { $playerPath })

function Invoke-Player([string] $Label, [string[]] $Arguments) {
    $stdout = Join-Path $output "$Label.stdout.log"
    $stderr = Join-Path $output "$Label.stderr.log"
    $command = $prefix + $Arguments
    & $exe @command 1> $stdout 2> $stderr
    [ordered]@{ exitCode = $LASTEXITCODE; stdout = $stdout; stderr = $stderr }
}

$info = Invoke-Player 'player-info' @('--player-info')
$identity = ([string](Get-Content -LiteralPath $info.stdout -Raw)).Trim()
if ($info.exitCode -ne 0 -or !$identity) { throw "The game did not report its identity. See $($info.stderr)." }
$report = [ordered]@{
    player = $playerPath
    playerSha256 = (Get-FileHash -LiteralPath $playerPath).Hash
    playerInfo = $identity
    mods = $mods
    fixtures = $fixtures
}
if ($managed) {
    $report.backendSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $playerPath) 'WindEngine.Mod.DotNet.dll')).Hash
} else {
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($playerPath))
    try {
        $report.machine = '{0:X4}' -f [uint16]$pe.PEHeaders.CoffHeader.Machine
        $report.cliHeaderRva = $pe.PEHeaders.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
        if ($report.machine -ne '8664' -or $report.cliHeaderRva -ne 0 -or $identity -cnotmatch '^X64 False ') {
            throw "Expected an x64 NativeAOT MemoryRewardGame. Found $identity."
        }
    } finally { $pe.Dispose() }
}

$replay = Invoke-Player 'linked-game' @('cast', $mods)
$gameLines = @(Get-Content -LiteralPath $replay.stdout)
$replay.frames = @($gameLines -cmatch '^Frame [0-9]+:').Count
$replay.matched = $replay.exitCode -eq 0 -and $replay.frames -eq 19 -and
    $gameLines -ccontains 'PASS cast: 19 game frames, net10.0 -> net11.0 -> net10.0 -> unload.'
$report.gameplay = $replay
$report.contracts = @(
    for ($index = 0; $index -lt $AdditionalCases.Count; $index++) {
        $cases = (Resolve-Path -LiteralPath $AdditionalCases[$index]).Path
        $count = @(Get-Content -LiteralPath $cases | Where-Object { ![string]::IsNullOrWhiteSpace($_) }).Count
        $run = Invoke-Player "contracts-$index" @('--replay-cases', $cases)
        $run.manifest = $cases
        $run.manifestSha256 = (Get-FileHash -LiteralPath $cases).Hash
        $run.caseCount = $count
        $run.matched = $run.exitCode -eq 0 -and $count -gt 0 -and
            (Get-Content -LiteralPath $run.stdout) -ccontains "PASS $count staged cases matched desktop CLR stdout."
        $run
    }
)
$receipt = Join-Path $output 'results.json'
$report | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $receipt
if (!$replay.matched -or ($report.contracts | Where-Object { !$_.matched })) {
    throw "A gameplay or contract replay failed. See $receipt."
}
Write-Output "Verified 19 linked-module gameplay frames. See $receipt."
