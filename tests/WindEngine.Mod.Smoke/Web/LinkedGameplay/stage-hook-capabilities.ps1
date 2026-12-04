#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $BundleDirectory,
    [string] $ReferenceGuest,
    [string] $StructFixtureDirectory
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$bundle = (Resolve-Path -LiteralPath $BundleDirectory).Path
if (!$ReferenceGuest) { $ReferenceGuest = Join-Path $repo 'artifacts/hook-references/bin/HookReferenceGuest/release/HookReferenceGuest.dll' }
if (!$StructFixtureDirectory) { $StructFixtureDirectory = Join-Path $repo 'artifacts/mod-hook-structures' }
$manifestPath = Join-Path $bundle 'manifest.json'
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json -AsHashtable
$destination = [IO.Directory]::CreateDirectory((Join-Path $bundle 'hook-capabilities')).FullName

function Stage([string] $Source, [string] $Name) {
    $sourcePath = (Resolve-Path -LiteralPath $Source).Path
    $target = Join-Path $destination $Name
    Copy-Item -LiteralPath $sourcePath -Destination $target -Force
    @{ file = "hook-capabilities/$Name"; sha256 = (Get-FileHash -LiteralPath $target).Hash }
}

$manifest.hookCapabilities = [ordered]@{
    files = @(
        Stage $ReferenceGuest 'HookReferenceGuest.dll'
        Stage (Join-Path $StructFixtureDirectory 'INITIAL/Guest.dll') 'vertex.dll'
        Stage (Join-Path $StructFixtureDirectory 'RELOADED/Guest.dll') 'vertex-replacement.dll'
        Stage (Join-Path $StructFixtureDirectory 'MISMATCH/Guest.dll') 'vertex-mismatch.dll'
    )
}
$manifest | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $manifestPath -Encoding utf8
