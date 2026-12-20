#requires -Version 7.2
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$Sha256,
    [string]$Archive,
    [string]$Feed = "$PSScriptRoot/../artifacts/packages"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version -cne $Version) {
    throw 'The selected version must match this checkout.'
}
if (!$Archive) {
    $name = "WindEngine.$Version.zip"
    gh release download "v$Version" --repo $env:GITHUB_REPOSITORY --pattern $name --dir $env:RUNNER_TEMP
    if ($LASTEXITCODE) { throw 'Release download failed.' }
    $Archive = Join-Path $env:RUNNER_TEMP $name
}
if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ne $Sha256) { throw 'Release checksum mismatch.' }
New-Item -ItemType Directory -Path $Feed -Force | Out-Null
if (Get-ChildItem -LiteralPath $Feed -File -Filter '*.nupkg') { throw 'Use a clean feed.' }
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
try {
    # Allow only flat, unique packages from the reviewed set.
    $expected = @(Get-ChildItem "$repo/tests/PackageContracts/api" -File -Filter '*.txt' |
        ForEach-Object { "$($_.BaseName).$Version.nupkg" })
    if (!$zip.Entries.Count -or (Compare-Object $expected $zip.Entries.FullName -CaseSensitive)) {
        throw 'Unexpected release contents. Check the package names, version and completeness.'
    }
    foreach ($entry in $zip.Entries) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $Feed $entry.Name), $false)
    }
} finally { $zip.Dispose() }
