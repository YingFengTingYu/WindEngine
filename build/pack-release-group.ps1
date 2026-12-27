#requires -Version 7.2
param(
    [Parameter(Mandatory)]
    [ValidateSet('general', 'apple', 'android', 'community', 'phone', 'linux')]
    [string]$Group
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$feed = Join-Path $repo 'artifacts/packages'
if (Get-ChildItem -LiteralPath $feed -File -Filter '*.nupkg') { throw 'Use a fresh checkout for each group.' }

function New-ReleasePackage([string]$Project) {
    dotnet pack "$repo/src/$Project" -c Release -o $feed -p:NuGetAudit=false -m:1 -v:q
    if ($LASTEXITCODE) { throw "Could not pack $Project." }
}

$oldValidation = $env:EnablePackageValidation
try {
    $env:EnablePackageValidation = 'true'
    switch ($Group) {
        general {
            & "$PSScriptRoot/pack-local.ps1" -Platforms Windows,Linux,FreeBSD,NetBSD,OpenBSD,Haiku,Web,BilibiliToy,Uwp,OpenHarmony,Tizen -Hosts Avalonia,SDL2,SDL3 -OutputDirectory $feed
            $env:EnablePackageValidation = $oldValidation
            & "$PSScriptRoot/pack-hotfix-ilruntime.ps1" -OutputDirectory $feed
        }
        apple {
            dotnet workload install ios tvos maccatalyst macos --skip-manifest-update --source https://api.nuget.org/v3/index.json
            if ($LASTEXITCODE) { throw 'Apple SDK installation failed.' }
            foreach ($name in 'iOS','tvOS','MacCatalyst','macOS') {
                New-ReleasePackage "platforms/WindEngine.Platforms.$name"
            }
        }
        android {
            dotnet workload install android --skip-manifest-update --source https://api.nuget.org/v3/index.json
            if ($LASTEXITCODE) { throw 'Android SDK installation failed.' }
            New-ReleasePackage 'platforms/WindEngine.Platforms.Android'
        }
        community {
            foreach ($name in 'Gnm','Gxm') { New-ReleasePackage "graphics/WindEngine.Graphics.$name" }
            foreach ($name in 'visionOS','iOS.Legacy','PS4.Homebrew','Switch.Homebrew','Vita.Homebrew') {
                New-ReleasePackage "platforms/WindEngine.Platforms.$name"
            }
        }
        phone {
            $env:EnablePackageValidation = $oldValidation
            New-ReleasePackage 'graphics/WindEngine.Graphics.Xna'
        }
        linux {
            $env:EnablePackageValidation = $oldValidation
            & "$PSScriptRoot/prepare-linux-publish-sdk.ps1" -Feed $feed
        }
    }
} finally { $env:EnablePackageValidation = $oldValidation }
& "$PSScriptRoot/verify-package-versions.ps1" -Feed $feed -ExpectedCommit (git -C $repo rev-parse HEAD)
