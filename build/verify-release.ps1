#requires -Version 7.2
param(
    [string]$Feed = "$PSScriptRoot/../artifacts/packages",
    [switch]$Desktop,
    [string]$Work = "$PSScriptRoot/../artifacts/release-checks"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$feed = (Resolve-Path -LiteralPath $Feed).Path
$baseline = Join-Path $repo 'tests/PackageContracts/api'
$project = Join-Path $repo 'tools/PackageContracts'
$version = ([xml](Get-Content -LiteralPath "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
& "$PSScriptRoot/verify-package-versions.ps1" -Version $version -Feed $feed -RequireDependencies
& "$PSScriptRoot/verify-license-packages.ps1" -Version $version -Feed $feed
& "$PSScriptRoot/measure-package-size.ps1" -Feed $feed | Format-Table | Out-Host
$selection = @()
if ($Desktop) {
    $selection = @('--subset')
    foreach ($name in Get-Content -LiteralPath "$repo/tests/PackageContracts/desktop.txt") {
        if (!(Test-Path -LiteralPath "$feed/$name.$version.nupkg")) { throw "Missing desktop package $name." }
    }
}
dotnet run --project $project -c Release -p:NuGetAudit=false -- verify $feed $baseline @selection
if ($LASTEXITCODE) { throw 'Package API baseline failed.' }

# Never validate against a previously restored build of the same version.
$run = Join-Path $Work ([guid]::NewGuid().ToString('N').Substring(0, 10))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$run = (Resolve-Path -LiteralPath $run).Path
$previous = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = Join-Path $run 'packages'
    & "$PSScriptRoot/verify-packages.ps1" -Version $version -Feed $feed -Work $run
    & "$PSScriptRoot/verify-guide.ps1" -Version $version -Feed $feed -Work $run
    & "$repo/tests/PackageContracts/negative.ps1" -Work $run
    & "$repo/tests/PackageContracts/release.ps1" -Work $run
} finally {
    $env:NUGET_PACKAGES = $previous
}
Write-Output "PASS WindEngine package checks for $version. Test outputs: $run"
