#requires -Version 7.2
param(
    [Parameter(Mandatory)][ValidateSet('release', 'workflow_dispatch')][string]$EventName,
    [Parameter(Mandatory)][string]$EventPath
)
$ErrorActionPreference = 'Stop'
$event = Get-Content -LiteralPath $EventPath -Raw | ConvertFrom-Json
$version = ([xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)).Project.PropertyGroup.Version

if ($EventName -eq 'release') {
    $release = $event.release
    if ($event.action -cne 'published' -or $release.draft -ne $false -or $release.tag_name -cne "v$version") {
        throw "Expected the published GitHub release v$version."
    }
    if ($release.prerelease -ne $version.Contains('-')) {
        throw 'The GitHub prerelease flag must agree with the package version.'
    }
    $lines = [regex]::Matches([string]$release.body, '(?im)^SHA256:[ \t]*([0-9a-f]{64})[ \t]*\r?$')
    if ($lines.Count -ne 1) { throw 'Include exactly one SHA256: <hash> line in the release notes.' }
    $hash = $lines[0].Groups[1].Value
    $publish = $true
} else {
    if ($event.inputs.version -cne $version) { throw "Expected version $version." }
    $hash = $event.inputs.sha256
    $publish = [string]$event.inputs.publish -eq 'true'
}
if ($hash -notmatch '\A[0-9a-f]{64}\z') { throw 'Invalid SHA-256.' }
if ($version -cnotmatch '\A\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\z' -or ($publish -and $version -match '-dev')) {
    throw 'Cannot publish a development build or use an invalid version.'
}
[pscustomobject]@{ Version = $version; Sha256 = $hash; Publish = $publish }
