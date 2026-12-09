#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [string] $X86Dotnet,
    [switch] $CheckModuleNames,
    [switch] $CheckRejectedReloads,
    [string] $ManagedPlayer,
    [ValidateSet('net10.0', 'net11.0')][string] $VisualBasicManifestFor,
    [ValidateSet('net10.0', 'net11.0')][string] $FSharpRulesFor,
    [switch] $UseAwardQueue,
    [switch] $UseNamedAwardQueue,
    [switch] $CheckJavaScriptReload
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ($CheckJavaScriptReload) { $CheckRejectedReloads = $true }
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/coins' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName

if ($ManagedPlayer) {
    $game = (Resolve-Path -LiteralPath $ManagedPlayer).Path
} else {
    $sdk = Join-Path $output 'player-sdk'
    dotnet build (Join-Path $repo 'samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj') -c Release --artifacts-path $sdk --nologo -v:q `
        -p:IncludeLinkedModuleReplay=true -p:UseSourceModBackend=true -p:PublishAot=false
    if ($LASTEXITCODE) { throw 'Could not build the managed CoinGame player.' }
    $game = Join-Path $sdk 'bin/Hello.Mod.Game/release/Hello.Mod.Game.dll'
}
if ($CheckJavaScriptReload) {
    $replacementJs = (Resolve-Path -LiteralPath (Join-Path (Split-Path -Parent $game) 'mods/round-v2.js')).Path
}
$stageOptions = @{
    OutputDirectory = $output
    ModApi = Join-Path (Split-Path -Parent $game) 'WindEngine.Mod.dll'
    CheckModuleNames = $CheckModuleNames
    CheckRejectedReloads = $CheckRejectedReloads
    UseAwardQueue = $UseAwardQueue
    UseNamedAwardQueue = $UseNamedAwardQueue
}
if ($VisualBasicManifestFor) { $stageOptions.VisualBasicManifestFor = $VisualBasicManifestFor }
if ($FSharpRulesFor) { $stageOptions.FSharpRulesFor = $FSharpRulesFor }
& (Join-Path $PSScriptRoot 'stage.ps1') @stageOptions
$mods = Join-Path $output 'mods'
. (Join-Path $PSScriptRoot 'read-replay.ps1')

function Test-ManagedCoins([string] $Runtime, [string] $ExpectedArchitecture) {
    $info = @(& $Runtime $game --linked-player-info)
    if ($LASTEXITCODE -or $info[0] -notmatch '^([A-Za-z0-9]+) True$') { throw 'Could not identify the managed CoinGame player.' }
    $architecture = $Matches[1]
    if ($ExpectedArchitecture -and $architecture -cne $ExpectedArchitecture) {
        throw "Expected $ExpectedArchitecture, got $architecture from $Runtime."
    }

    foreach ($target in 'net10.0', 'net11.0') {
        $prefix = Join-Path $output "managed-$($architecture.ToLowerInvariant())-$target"
        $playerArgs = @('--linked-coins', $mods, $target)
        if ($CheckRejectedReloads) {
            $prefix += '-recovery'
            $playerArgs += '--check-rejected-reloads'
            if ($CheckJavaScriptReload) { $playerArgs += $replacementJs }
        }
        $lines = @(& $Runtime $game @playerArgs 2>"$prefix.stderr.log")
        $exitCode = $LASTEXITCODE
        [IO.File]::WriteAllLines("$prefix.stdout.log", [string[]] $lines)
        $replay = Read-CoinGameReplay $lines $target -CheckRejectedReloads:$CheckRejectedReloads -CheckJavaScriptReload:$CheckJavaScriptReload
        if ($exitCode -or !$replay.matched) {
            throw "CoinGame did not verify the $target switch on $architecture. See $prefix.stdout.log and $prefix.stderr.log."
        }

        [ordered]@{
            architecture = $architecture
            initialGuest = $target
            firstAward = $replay.firstAward
            replacementAward = $replay.replacementAward
            frames = $replay.frames.Count
            finalTotal = $replay.finalTotal
            wideScores = $replay.wideScores
            log = "$prefix.stdout.log"
        }
    }
}

$results = @(Test-ManagedCoins 'dotnet')
if ($X86Dotnet) { $results += @(Test-ManagedCoins (Resolve-Path -LiteralPath $X86Dotnet).Path 'X86') }
$results | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output 'managed.json')
Write-Output "Verified $($results.Count) linked CoinGame switches. Logs and managed.json are in $output."
