#requires -Version 7.2
param(
    [Parameter(Mandatory)][ValidateSet('push', 'workflow_dispatch')][string]$EventName,
    [Parameter(Mandatory)][string]$EventPath
)
$ErrorActionPreference = 'Stop'
$event = Get-Content -LiteralPath $EventPath -Raw | ConvertFrom-Json
$version = ([xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)).Project.PropertyGroup.Version

if ($EventName -eq 'push') {
    if ($event.ref -cne "refs/tags/v$version" -or $event.created -ne $true -or $event.deleted -ne $false) {
        throw "Expected a new v$version tag."
    }
    $publish = $true
} else {
    if ($event.ref -cnotin 'refs/heads/main', 'main' -or $event.inputs.version -cne $version) {
        throw "Expected version $version on main."
    }
    $publish = [string]$event.inputs.publish -eq 'true'
}
if ($version -cnotmatch '\A\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?\z' -or ($publish -and $version -match '-dev')) {
    throw 'Cannot publish a development build or use an invalid version.'
}
[pscustomobject]@{ Version = $version; Publish = $publish }
