#requires -Version 7.2
param(
    [string]$Feed = "$PSScriptRoot/../artifacts/packages",
    [string]$PhoneRefs = $env:WP71ReferenceAssemblies,
    [switch]$UseExistingFeed
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$revision = git -C $repo rev-parse HEAD
if ($LASTEXITCODE -or (git -C $repo status --porcelain)) { throw 'Commit all release inputs before packaging.' }
New-Item -ItemType Directory -Path $Feed -Force | Out-Null
$feed = (Resolve-Path -LiteralPath $Feed).Path
if (!$UseExistingFeed) {
    if (Get-ChildItem -LiteralPath $feed -File -Filter '*.nupkg') { throw 'Select a fresh release feed.' }
    if (!$PhoneRefs) { throw 'Set WP71ReferenceAssemblies to the phone SDK reference directory.' }
    $old = $env:EnablePackageValidation
    try {
        $env:EnablePackageValidation = 'true'
        & "$PSScriptRoot/pack-local.ps1" -Platforms Windows,Linux,FreeBSD,NetBSD,OpenBSD,Haiku,Web,BilibiliToy,Android,Uwp,iOS,tvOS,MacCatalyst,macOS,OpenHarmony,visionOS,iOS.Legacy,PS4,Switch,Vita,Tizen -Hosts Avalonia,SDL2,SDL3 -OutputDirectory $feed
    } finally { $env:EnablePackageValidation = $old }
    dotnet pack "$repo/src/graphics/WindEngine.Graphics.Xna" -c Release -o $feed "-p:PhoneRefs=$PhoneRefs" -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Phone driver packaging failed.' }
    & "$PSScriptRoot/pack-hotfix-ilruntime.ps1" -OutputDirectory $feed
    & "$PSScriptRoot/prepare-linux-publish-sdk.ps1" -Feed $feed
}
& "$PSScriptRoot/verify-package-versions.ps1" -ExpectedCommit $revision -RequireDependencies -Feed $feed
& "$PSScriptRoot/verify-release.ps1" -Feed $feed
$archive = Join-Path (Split-Path $feed -Parent) "WindEngine.$version.zip"
$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($package in Get-ChildItem -LiteralPath $feed -Filter 'WindEngine.*.nupkg' -File | Sort-Object Name) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $package.FullName, $package.Name,
            [IO.Compression.CompressionLevel]::NoCompression)
    }
} finally { $zip.Dispose() }
Get-FileHash -LiteralPath $archive -Algorithm SHA256
