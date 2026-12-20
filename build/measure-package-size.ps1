#requires -Version 7.2
param([string]$Feed = "$PSScriptRoot/../artifacts/packages")
$ErrorActionPreference = 'Stop'

# Compressed entry sizes exclude ZIP metadata. TotalMiB includes the entire archive.
foreach ($file in Get-ChildItem -LiteralPath $Feed -Filter 'WindEngine.*.nupkg' -File | Sort-Object Name) {
    if ($file.Name -notmatch '^(WindEngine(?:\.(?:Build|Pack)(?:\.(?:osx|win|linux)-(?:arm64|x64))?)?)\.\d') { continue }
    $id = $Matches[1]
    $assets = $native = 0L
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -match '^(assets|tools/[^/]+(?:/any)?/wind-assets)/') {
                $assets += $entry.CompressedLength
            } elseif ($entry.FullName -match '(^|/)runtimes/[^/]+/native/') {
                $native += $entry.CompressedLength
            }
        }
    } finally { $zip.Dispose() }
    [pscustomobject]@{
        Package = $id
        TotalMiB = [math]::Round($file.Length / 1MB, 2)
        AssetsMiB = [math]::Round($assets / 1MB, 2)
        NativeMiB = [math]::Round($native / 1MB, 2)
    }
}
