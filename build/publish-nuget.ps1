#requires -Version 7.2
# Only run in the publish job after verifying the full archive in a fresh checkout.
$ErrorActionPreference = 'Stop'
if (!$env:NUGET_API_KEY) { throw 'Missing the temporary key from NuGet/login.' }
$version = ([xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if (!$version -or $version -match '-dev') { throw 'Development packages cannot be published.' }

function Get-PackageContents([string]$Path) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($entry in $zip.Entries) {
            # NuGet.org adds a repository signature to the unsigned release package.
            if ($entry.FullName -ceq '.signature.p7s') { continue }
            $stream = $entry.Open()
            try { "$((Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash) $($entry.FullName)" }
            finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
}

function Test-AlreadyPublished([IO.FileInfo]$Package) {
    $id = $Package.Name.Substring(0, $Package.Name.Length - ".$version.nupkg".Length).ToLowerInvariant()
    $url = "https://api.nuget.org/v3-flatcontainer/$id"
    $index = Invoke-RestMethod -Uri "$url/index.json" -SkipHttpErrorCheck -StatusCodeVariable status -TimeoutSec 60
    if ($status -eq 404) { return $false }
    if ($status -ne 200 -or !$index.versions) { throw "Cannot inspect the NuGet index for $id." }
    if ($version -notin $index.versions) { return $false }

    $public = Join-Path $env:RUNNER_TEMP $Package.Name
    Invoke-WebRequest -Uri "$url/$($version.ToLowerInvariant())/$($Package.Name.ToLowerInvariant())" -OutFile $public
    if (Compare-Object @(Get-PackageContents $Package.FullName) @(Get-PackageContents $public) -CaseSensitive) {
        throw "NuGet already contains different files for $id $version."
    }
    return $true
}

$packages = Get-ChildItem -LiteralPath "$PSScriptRoot/../artifacts/packages" -File -Filter "WindEngine.*$version.nupkg" |
    Sort-Object Name
if (!$packages) { throw 'No packages found.' }
# Reject a conflicting version before uploading any of the remaining packages.
$pending = foreach ($package in $packages) {
    if (Test-AlreadyPublished $package) { Write-Host "Already published and verified $($package.Name)" }
    else { $package }
}
foreach ($package in $pending) {
    dotnet nuget push $package.FullName --source https://api.nuget.org/v3/index.json --api-key $env:NUGET_API_KEY --no-symbols --timeout 600
    if ($LASTEXITCODE) { throw "Upload failed for $($package.Name)." }
}
