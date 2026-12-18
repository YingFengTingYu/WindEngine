param(
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'osx-arm64', 'osx-x64')]
    [string]$Runtime = 'win-x64',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$folder = Join-Path $root 'artifacts/PackStudio'
$release = Join-Path $folder ("WindEngine.PackStudio-$Runtime-" + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
dotnet publish (Join-Path $root 'tools/WindEngine.PackStudio') -c $Configuration -r $Runtime --self-contained true -p:NuGetAudit=false -p:DebugType=None -o $release
if ($LASTEXITCODE) { throw 'Studio publish failed.' }

# Include the notices of the .NET runtime actually selected by publish.
$deps = Get-Content -Raw (Join-Path $release 'WindEngine.PackStudio.deps.json') | ConvertFrom-Json -AsHashtable
$prefix = "runtimepack.Microsoft.NETCore.App.Runtime.$Runtime/"
$runtimePack = $deps.libraries.Keys | Where-Object { $_.StartsWith($prefix) } | Select-Object -First 1
$runtimeDir = Join-Path (Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source) 'packs'
$packageRoot = (Get-Content -Raw (Join-Path $root 'tools/WindEngine.PackStudio/obj/project.assets.json') | ConvertFrom-Json -AsHashtable).packageFolders.Keys | Select-Object -First 1
if ($runtimePack) {
    $version = $runtimePack.Substring($prefix.Length)
    $runtimeDir = Join-Path $runtimeDir "Microsoft.NETCore.App.Runtime.$Runtime/$version"
    if (!(Test-Path -LiteralPath $runtimeDir)) {
        $runtimeDir = Join-Path $packageRoot "microsoft.netcore.app.runtime.$Runtime/$version"
    }
    $notices = New-Item -ItemType Directory -Path (Join-Path $release 'licenses/DotNet') -Force
    Copy-Item -LiteralPath (Join-Path $runtimeDir 'LICENSE.TXT'),(Join-Path $runtimeDir 'THIRD-PARTY-NOTICES.TXT') -Destination $notices.FullName
}

foreach ($entry in 'Examples/Island.wprofile', 'Examples/Crystal/assets/Crystal.png', 'Examples/Glow/scripts/main.lua', 'licenses/PackStudio/MIT.txt') {
    if (!(Test-Path -LiteralPath (Join-Path $release $entry))) { throw "Missing distribution file: $entry" }
}
[System.IO.Compression.ZipFile]::CreateFromDirectory($release, "$release.zip", [System.IO.Compression.CompressionLevel]::Optimal, $true)
Write-Output "$release.zip"
