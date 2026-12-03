#Requires -Version 7.4
[CmdletBinding()]
param([string] $OutputDirectory, [string] $X86Dotnet)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/coins' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
& (Join-Path $PSScriptRoot 'stage.ps1') -OutputDirectory $output

$sdk = Join-Path $output 'player-sdk'
dotnet build (Join-Path $repo 'samples/Hello.Mod.Game/Hello.Mod.Game.csproj') -c Release --artifacts-path $sdk --nologo -v:q `
    -p:IncludeLinkedModuleReplay=true -p:UseSourceModBackend=true -p:PublishAot=false
if ($LASTEXITCODE) { throw 'Could not build the managed CoinGame player.' }
$game = Join-Path $sdk 'bin/Hello.Mod.Game/release/Hello.Mod.Game.dll'
$mods = Join-Path $output 'mods'

function Test-ManagedCoins([string] $Runtime, [string] $ExpectedArchitecture) {
    $info = @(& $Runtime $game --linked-player-info)
    if ($LASTEXITCODE -or $info[0] -notmatch '^([A-Za-z0-9]+) True$') { throw 'Could not identify the managed CoinGame player.' }
    $architecture = $Matches[1]
    if ($ExpectedArchitecture -and $architecture -cne $ExpectedArchitecture) {
        throw "Expected $ExpectedArchitecture, got $architecture from $Runtime."
    }

    foreach ($target in 'net10.0', 'net11.0') {
        $prefix = Join-Path $output "managed-$($architecture.ToLowerInvariant())-$target"
        $lines = @(& $Runtime $game --linked-coins $mods $target 2>"$prefix.stderr.log")
        $exitCode = $LASTEXITCODE
        [IO.File]::WriteAllLines("$prefix.stdout.log", [string[]] $lines)
        $frames = @($lines -cmatch 'award= *\d+ total= *\d+ bar= *\d+px$')
        $first, $replacement, $total = if ($target -eq 'net10.0') { 34, 37, 224 } else { 37, 34, 218 }
        if ($exitCode -or $frames.Count -ne 12 -or $frames[4] -cnotmatch "^\+ C# DLL +award=$first " -or
            $frames[5] -cnotmatch "^Reload C# DLL +award=$replacement " -or
            $frames[-1] -cnotmatch "^Resume base game +award=11 total=$total bar=11px$" -or
            $lines[-1] -cne 'PASS WindEngine player Mod game loop') {
            throw "CoinGame did not verify the $target switch on $architecture. See $prefix.stdout.log and $prefix.stderr.log."
        }

        [ordered]@{
            architecture = $architecture
            initialGuest = $target
            firstAward = $first
            replacementAward = $replacement
            frames = $frames.Count
            finalTotal = $total
            log = "$prefix.stdout.log"
        }
    }
}

$results = @(Test-ManagedCoins 'dotnet')
if ($X86Dotnet) { $results += @(Test-ManagedCoins (Resolve-Path -LiteralPath $X86Dotnet).Path 'X86') }
$results | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output 'managed.json')
Write-Output "Verified $($results.Count) linked CoinGame switches. Logs and managed.json are in $output."
