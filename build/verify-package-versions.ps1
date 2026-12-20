#requires -Version 7.2
param(
    [string]$Version,
    [string]$Feed = "$PSScriptRoot/../artifacts/packages",
    [string]$ExpectedCommit,
    [switch]$RequireDependencies
)
$ErrorActionPreference = 'Stop'
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)).Project.PropertyGroup.Version
}
function Read-PackageXml([IO.Compression.ZipArchiveEntry]$Entry) {
    $stream = $Entry.Open()
    try {
        $document = [xml]::new()
        $document.Load($stream)
        return $document
    } finally { $stream.Dispose() }
}

$packages = @(Get-ChildItem -LiteralPath $Feed -File -Filter 'WindEngine.*.nupkg')
if (!$packages.Count) { throw "No WindEngine packages in $Feed." }
$hosts = 'WindEngine.Hosts.SDL2', 'WindEngine.Hosts.SDL3', 'WindEngine.Platforms.Linux'
$revision = $ExpectedCommit
$friendFile = "$PSScriptRoot/../tests/PackageContracts/api/friends.tsv"
$friends = Import-Csv -LiteralPath $friendFile -Delimiter "`t" -Header Owner, Friend
$dependencies = 0
$selectors = 0
foreach ($file in $packages) {
    $zip = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        $spec = @($zip.Entries | Where-Object FullName -Match '^[^/]+\.nuspec$')
        if ($spec.Count -ne 1) { throw "Expected one root .nuspec in $($file.Name)." }
        $xml = Read-PackageXml $spec[0]
        $metadata = $xml.package.metadata
        $id = $metadata.id
        if ($metadata.version -cne $Version -or $file.Name -ne "$id.$Version.nupkg") {
            throw "$($file.Name) declares $id $($metadata.version). Expected $id $Version."
        }
        if (!$metadata.description -or $metadata.description -eq 'Package Description' -or
            !$metadata.readme -or !$zip.GetEntry($metadata.readme) -or !$zip.GetEntry('LICENSE')) {
            throw "$id is missing a description, README or WindEngine license."
        }
        if ($id -eq 'WindEngine.Animation.Spine') {
            if ($metadata.license.type -ne 'file' -or $metadata.license.InnerText -cne 'licenses/Spine/LICENSE' -or
                !$zip.GetEntry($metadata.license.InnerText)) { throw "$id requires the Spine runtime license." }
        } elseif ($metadata.license.type -ne 'expression' -or $metadata.license.InnerText -cne 'MIT') {
            throw "$id must declare the WindEngine MIT license."
        }
        if (!$metadata.repository.url -or !$metadata.repository.commit) { throw "$id lacks repository metadata." }
        if (!$revision) { $revision = $metadata.repository.commit }
        if ($revision -ne $metadata.repository.commit) { throw "$id was built from a different revision." }
        # An assembly that can use another package's internals must pin that package in every TFM.
        foreach ($pair in $friends | Where-Object Friend -EQ $id) {
            $groups = @($xml.SelectNodes("//*[local-name()='dependencies']/*[local-name()='group']"))
            if (!$groups.Count) { throw "$id has no dependency groups." }
            foreach ($group in $groups) {
                $owner = @($group.dependency | Where-Object id -EQ $pair.Owner)
                if ($owner.Count -ne 1 -or $owner[0].version -cne "[$Version]") {
                    throw "$id must reference $($pair.Owner) [$Version] on $($group.targetFramework)."
                }
            }
        }
        # NuGet writes a version per framework dependency group.
        foreach ($dep in $xml.SelectNodes("//*[local-name()='dependency']")) {
            if ($dep.id -notmatch '^WindEngine($|\.)') { continue }
            if ($dep.version -cnotin $Version, "[$Version]") {
                throw "$id references $($dep.id) $($dep.version). Expected $Version."
            }
            if ($RequireDependencies -and !(Test-Path -LiteralPath "$Feed/$($dep.id).$Version.nupkg" -PathType Leaf)) {
                throw "$id depends on missing package $($dep.id) $Version."
            }
            $dependencies++
        }
        if ($id -in $hosts) {
            $entry = $zip.GetEntry('tools/windows-publish/Version.props')
            if (!$entry) { throw "$id is missing the Linux publish SDK version." }
            $sdkVersion = (Read-PackageXml $entry).Project.PropertyGroup.WindPublishSdkVersion
            if ($sdkVersion -cne $Version) { throw "$id selects publish SDK $sdkVersion. Expected $Version." }
            $selectors++
        }
    } finally { $zip.Dispose() }
}
Write-Output "PASS $Version ($($packages.Count) packages, $dependencies internal dependencies, $selectors Linux SDK selectors)."
