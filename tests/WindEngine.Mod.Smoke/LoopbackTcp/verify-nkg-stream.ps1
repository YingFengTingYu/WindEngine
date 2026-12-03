#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $NkgFixtureRoot,
    [string] $OutputDirectory,
    [string] $ModPackageVersion,
    [string] $StagedGuestDirectory,
    [string] $NkgProofDirectory,
    [string] $LoopbackGuestDirectory,
    [string] $GamePlayer,
    [string] $ContractManifest,
    [ValidateRange(1, 20)] [int] $GameRuns = 1,
    [switch] $Standalone,
    [switch] $PrepareOnly
)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/nkg-stream' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dotnet = (Get-Command dotnet).Source
$common = @('-c', 'Release', '--nologo', '-v:q')
if ($ModPackageVersion) { $common += "-p:ModPackageVersion=$ModPackageVersion" }

$baseline = Get-Content -Raw -LiteralPath "$PSScriptRoot/../CoreClrOracle/upstream-baseline.json" | ConvertFrom-Json -AsHashtable
$original = 'ManagedNet10.NkgSmoke.dll'
$pinned = [ordered]@{}
foreach ($name in $baseline.nkgDlls.Keys) { $pinned[$name] = $baseline.nkgDlls[$name] }
$pinned[$original] = $baseline.fixtureDlls.'ManagedNet10.NkgSmoke'

function Assert-PinnedInput([string] $Path, [string] $Hash) {
    if ((Get-ReplayDigest $Path) -cne $Hash) { throw "Changed pinned NKG input $Path." }
}

if ($StagedGuestDirectory) {
    $stage = (Resolve-Path -LiteralPath $StagedGuestDirectory).Path
} else {
    if (!$NkgFixtureRoot) { $NkgFixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
    $inputs = (Resolve-Path -LiteralPath $NkgFixtureRoot).Path
    foreach ($name in $baseline.nkgDlls.Keys) {
        Assert-PinnedInput "$inputs/NkgDependencies/$name" $pinned[$name]
    }
    $originalGuest = Join-Path $inputs "NkgSmoke/$original"
    Assert-PinnedInput $originalGuest $pinned[$original]
    $guestSdk = Join-Path $output 'guest-sdk'
    & $dotnet build "$PSScriptRoot/Guest/NkgStream/NkgStreamGuest.csproj" --artifacts-path $guestSdk "-p:NkgFixtureRoot=$inputs" @common *> "$output/guest-build.log"
    if ($LASTEXITCODE) { throw "Guest build failed. See $output/guest-build.log." }
    $stage = Join-Path $guestSdk 'bin/NkgStreamGuest/release'
    Copy-Item -LiteralPath $originalGuest -Destination $stage
}

foreach ($name in $pinned.Keys) { Assert-PinnedInput "$stage/$name" $pinned[$name] }
$guest = Join-Path $stage 'NkgStreamGuest.dll'
$report = [ordered]@{
    guestDirectory = $stage
    guestSha256 = Get-ReplayDigest $guest
    nkg = $pinned
}
if ($PrepareOnly) {
    $report | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$output/staged-inputs.json"
    Write-Output $stage
    return
}

if ($GamePlayer) {
    $game = (Resolve-Path -LiteralPath $GamePlayer).Path
} else {
    $gameSdk = Join-Path $output 'game-sdk'
    & $dotnet build "$PSScriptRoot/LoopbackTcp.csproj" --artifacts-path $gameSdk @common *> "$output/game-build.log"
    if ($LASTEXITCODE) { throw "Game host build failed. See $output/game-build.log." }
    $game = Join-Path $gameSdk 'bin/LoopbackTcp/release/LoopbackTcp.dll'
}

$report.modPackageVersion = $ModPackageVersion
$report.hostSha256 = Get-ReplayDigest $game
$report.runs = [ordered]@{}
$runner = $dotnet
$entry = @($game)
$native = [IO.Path]::GetExtension($game) -ieq '.exe'
if ($native) {
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($game))
    try {
        $report.hostMachine = '{0:X4}' -f [uint16]$pe.PEHeaders.CoffHeader.Machine
        $report.hostCliHeaderRva = $pe.PEHeaders.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
        if ($report.hostMachine -cne '8664' -or $report.hostCliHeaderRva -ne 0 -or $pe.PEHeaders.CorHeader) {
            throw "Expected a native Windows x64 PE at $game."
        }
    } finally { $pe.Dispose() }
    $runner = $game
    $entry = @()
} else {
    $report.backendSha256 = Get-ReplayDigest (Join-Path (Split-Path $game) 'WindEngine.Mod.DotNet.dll')
}

$identity = Invoke-ReplayProcess $runner ($entry + '--player-info') $output "$output/player-info"
if ($identity.exit -ne 0 -or $identity.lines.Count -ne 1 -or
    $identity.lines[0] -cnotmatch '^(?<architecture>\w+) (?<dynamic>True|False) (?<version>\S+)$') {
    throw "The game did not identify its backend. See $output/player-info.stdout.log."
}
$report.hostArchitecture = $Matches.architecture
$report.hostDynamicCode = $Matches.dynamic -ceq 'True'
$report.backendInformationalVersion = $Matches.version
if ($native -and ($report.hostArchitecture -cne 'X64' -or $report.hostDynamicCode)) {
    throw "Expected an x64 NativeAOT player at $game."
}
if ($ModPackageVersion) {
    $name = 'WindEngine.Mod.DotNet'
    if (($report.backendInformationalVersion -split '\+', 2)[0] -cne $ModPackageVersion) {
        throw 'The game reported a different backend package version.'
    }
    if (!$native) {
        $dependencies = Get-Content -Raw -LiteralPath ([IO.Path]::ChangeExtension($game, '.deps.json')) | ConvertFrom-Json -AsHashtable
        if ($dependencies.libraries["$name/$ModPackageVersion"].type -cne 'package') { throw 'The game did not reference the selected NuGet package.' }
    }
    $archivePath = Join-Path $repo "artifacts/packages/$name.$ModPackageVersion.nupkg"
    if (Test-Path -LiteralPath $archivePath) {
        $report.backendPackageSha256 = Get-ReplayDigest $archivePath
        $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            $image = $archive.GetEntry("lib/net10.0/$name.dll").Open()
            try { $report.backendPackageDllSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($image)) }
            finally { $image.Dispose() }
            if (!$native -and $report.backendPackageDllSha256 -cne $report.backendSha256) {
                throw 'Packaged backend DLL hash differs from the game dependency.'
            }
        }
        finally { $archive.Dispose() }
    }
}

function Invoke-Observation([string] $RunName, [string] $Program, [string[]] $Arguments, [int] $Timeout = 45000) {
    try {
        $run = Invoke-ReplayProcess $Program $Arguments $output (Join-Path $output $RunName) $Timeout
        $result = [ordered]@{
            exitCode = $run.exit
            diagnostic = @($run.errorText -split '\r?\n' | Where-Object { $_ -match 'Exception:' } | Select-Object -First 8)
        }
    } catch {
        $run = @{ lines = @() }
        $result = [ordered]@{ exitCode = $null; diagnostic = @($_.Exception.Message) }
    }
    $report.runs[$RunName] = $result
    @{ result = $result; lines = $run.lines }
}

function Invoke-Stream([string] $RunName, [string] $Mode, [string] $Program, [string[]] $Arguments) {
    $run = Invoke-Observation $RunName $Program $Arguments
    $result = $run.result
    $result.snapshots = @($run.lines -cmatch '^event: snapshot,').Count
    $result.health = $run.lines -ccontains "PASS $Mode GET /_nkg/debug/health returned HTTP 200 and status ok."
    $result.headers = $run.lines -ccontains 'HTTP/1.1 200 text/event-stream'
    $result.listenerReleased = $run.lines -ccontains "PASS $Mode listener refused connections after unload."
    $result.passed = $result.exitCode -eq 0 -and $result.headers -and $result.snapshots -eq 3 -and
        $result.listenerReleased -and ($Mode -ceq 'desktop' -or $result.health)
}

if ($NkgProofDirectory) {
    $proof = (Resolve-Path -LiteralPath $NkgProofDirectory).Path
    foreach ($name in $pinned.Keys) { Assert-PinnedInput "$proof/$name" $pinned[$name] }
    $report.nkgProof = [ordered]@{
        adapterSha256 = Get-ReplayDigest "$proof/Adapter.dll"
        healthGuestSha256 = Get-ReplayDigest "$proof/NkgHealthGuest.dll"
    }
    $run = Invoke-Observation 'game-nkg-proof' $runner ($entry + @('game', '--nkg', $proof))
    $run.result.oldEntry = $run.lines -ccontains 'PASS game ManagedNet10.NkgSmoke.Program.RunHostingWebDebugStartSmoke and fixed port release'
    $run.result.defaultHealth = @($run.lines -cmatch '^PASS game NKG GET /_nkg/debug/health returned 200 and status ok at .+, then closed the listener$').Count -eq 1
    $run.result.passed = $run.result.exitCode -eq 0 -and $run.result.oldEntry -and $run.result.defaultHealth
}
if ($LoopbackGuestDirectory) {
    $loopback = (Resolve-Path -LiteralPath $LoopbackGuestDirectory).Path
    $run = Invoke-Observation 'game-loopback' $runner ($entry + @('game', '--guests', $loopback))
    $run.result.passes = @($run.lines -cmatch '^PASS game net1[01]\.0 loopback TCP$')
    $run.result.passed = $run.result.exitCode -eq 0 -and $run.result.passes.Count -eq 2
}
if ($ContractManifest) {
    $manifest = (Resolve-Path -LiteralPath $ContractManifest).Path
    $report.contractManifestSha256 = Get-ReplayDigest $manifest
    $run = Invoke-Observation 'game-contracts' $runner ($entry + @('game', '--replay-cases', $manifest)) 120000
    $run.result.passes = @($run.lines -cmatch '^PASS ')
    $run.result.passed = $run.result.exitCode -eq 0 -and
        @($run.lines -cmatch '^PASS [1-9][0-9]* staged cases matched desktop CLR stdout\.$').Count -eq 1
}

Invoke-Stream 'desktop' 'desktop' $dotnet @($guest)
if ($Standalone) { Invoke-Stream 'standalone' 'standalone' $runner ($entry + @('standalone', '--nkg-stream', $stage)) }
for ($i = 1; $i -le $GameRuns; $i++) {
    $runName = if ($i -eq 1) { 'game' } else { "game-$i" }
    Invoke-Stream $runName 'game' $runner ($entry + @('game', '--nkg-stream', $stage))
}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$output/results.json"
if ((Get-ReplayDigest $game) -cne $report.hostSha256 -or (Get-ReplayDigest $guest) -cne $report.guestSha256) {
    throw 'The game or NKG guest changed during replay.'
}
if ($report.runs.Values | Where-Object { !$_.passed }) {
    throw "NKG streaming or a requested control failed. See $output/results.json and the process logs."
}
Write-Output "Desktop and WindEngine each received three NKG snapshots. See $output/results.json."
