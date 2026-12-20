#requires -Version 7.2
param(
    [Parameter(Mandatory)][string]$Feed,
    [string]$Work = "$PSScriptRoot/../artifacts/tool-checks"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$feed = (Resolve-Path -LiteralPath $Feed).Path
$run = Join-Path $Work ([guid]::NewGuid().ToString('N').Substring(0,10))
New-Item -ItemType Directory -Path $run | Out-Null
$run = (Resolve-Path -LiteralPath $run).Path
$previous = $env:NUGET_PACKAGES
try {
    $env:NUGET_PACKAGES = "$run/packages"
    [xml]$config = '<configuration><packageSources><clear/><add key="local" value="."/></packageSources><packageSourceMapping><clear/></packageSourceMapping></configuration>'
    $config.configuration.packageSources.add.value = $feed
    $config.Save("$run/NuGet.Config")
    dotnet tool install "WindEngine.Pack.$rid" --tool-path "$run/cli" --version $version --configfile "$run/NuGet.Config"
    if ($LASTEXITCODE) { throw 'Cannot install the host-specific WindPack.' }
    Set-Content -LiteralPath "$run/input.json" -Value '{"package":"archive","namespace":"Archive","class":"ArchiveAssets","resources":[{"id":"Badge","group":"boot","type":"wind.binary","source":"badge.bin"}]}'
    [IO.File]::WriteAllBytes("$run/badge.bin", [byte[]](0,1,127,128,255))
    & "$run/cli/windpack" bundle "$run/input.json" "$run/archive.catalog"
    if ($LASTEXITCODE) { throw 'Cannot run the host-specific WindPack.' }
    foreach ($file in Get-ChildItem "$repo/tests/PackageContracts/fixtures/dev.101" -File | Where-Object Extension -in '.bundle','.catalog') {
        if ((Get-FileHash "$run/$($file.Name)").Hash -ne (Get-FileHash $file.FullName).Hash) { throw "$($file.Name) changed." }
    }
    if ($IsWindows) {
        & "$PSScriptRoot/verify-guide.ps1" -Feed $feed -Work $run -ToolHost $rid
    }
    Write-Output "PASS isolated $rid tool installation and resource build."
} finally { $env:NUGET_PACKAGES = $previous }
