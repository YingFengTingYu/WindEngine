#requires -Version 7.2
param(
    [Parameter(Mandatory)][ValidateSet('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64')]
    [string]$ToolHost,
    [string]$Feed = "$PSScriptRoot/../artifacts/tool-hosts"
)
$ErrorActionPreference = 'Stop'
$ToolHost = $ToolHost.ToLowerInvariant()
$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$Feed = [IO.Path]::GetFullPath($Feed)
foreach ($tool in 'Build','Pack') {
    dotnet pack "$repo/tools/WindEngine.$tool" -c Release -o $Feed "-p:WindEngineToolHost=$ToolHost" -p:NuGetAudit=false -v:q
    if ($LASTEXITCODE) { throw "Failed to pack $tool for $ToolHost." }
    $id = "WindEngine.$tool.$ToolHost"
    $zip = [IO.Compression.ZipFile]::OpenRead("$Feed/$id.$version.nupkg")
    try {
        $entries = $zip.Entries.FullName
        $actual = @($entries | ForEach-Object { if ($_ -match '/runtimes/([^/]+)/') { $Matches[1] } } | Sort-Object -Unique)
        $expected = @($ToolHost)
        if ($ToolHost.StartsWith('osx-')) { $expected += 'osx' }
        if ((Compare-Object $expected $actual) -or ($entries -match '/wind-assets/')) { throw "Unexpected payload in $id." }
        if ($tool -eq 'Build' -and "buildTransitive/$id.targets" -notin $entries) { throw "Missing MSBuild targets in $id." }
    } finally { $zip.Dispose() }
}
& "$PSScriptRoot/verify-license-packages.ps1" -Feed $Feed
& "$PSScriptRoot/measure-package-size.ps1" -Feed $Feed
