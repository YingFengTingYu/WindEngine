param([string]$Version)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$manifest = Get-Content (Join-Path $repoRoot 'licenses/packages.json') -Raw | ConvertFrom-Json -AsHashtable
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packages = @(Get-ChildItem (Join-Path $repoRoot "artifacts/packages/*.$Version.nupkg") -Exclude "ManagedILInterpreter.$Version.nupkg")
if ($packages.Count -eq 0) {
    throw "No local packages for $Version."
}
foreach ($package in $packages) {
    $name = $package.Name.Substring(0, $package.Name.Length - ".$Version.nupkg".Length)
    $expected = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
    $policy = $manifest.packages[$name]
    $components = @($policy.components)
    foreach ($bundle in $policy.bundles) {
        $components += $manifest.packages[$bundle].components
    }
    foreach ($component in ($components | Sort-Object -Unique)) {
        foreach ($file in $manifest.components[$component]) {
            $expected["licenses/$component/$([IO.Path]::GetFileName($file.file))"] = $file.sha256
        }
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $actual = @($archive.Entries | Where-Object { $_.FullName.StartsWith('licenses/', [StringComparison]::Ordinal) })
        if ($actual.Count -ne $expected.Count) {
            throw "$name has unexpected license files: $($actual.Count), expected $($expected.Count)."
        }
        foreach ($entry in $actual) {
            if (!$expected.ContainsKey($entry.FullName)) {
                throw "$name contains unrelated license $($entry.FullName)."
            }
            $stream = $entry.Open()
            try {
                $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()
            }
            finally {
                $stream.Dispose()
            }
            if ($hash -cne $expected[$entry.FullName]) {
                throw "$name changed license $($entry.FullName)."
            }
        }
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -match '^lib/net(?!10\.)') {
                throw "Non-.NET 10 library in $name : $($entry.FullName)"
            }
            if ($entry.FullName -match '^tools/.+/licenses/') {
                throw "Duplicated tool license tree in $name."
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}
Write-Output "PASS: $($packages.Count) packages contain only their declared license increments and .NET 10 library assets."
