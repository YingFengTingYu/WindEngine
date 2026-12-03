#Requires -Version 7.4
[CmdletBinding()]
param([string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/coins' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'

$version = (dotnet --version).Trim()
$sdkInfo = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdkInfo -notmatch '\[(.+)\]$') { throw "Could not locate .NET SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$packRoot = Join-Path (Split-Path $Matches[1] -Parent) 'packs/Microsoft.NETCore.App.Ref'

dotnet build (Join-Path $repo 'src/mod/WindEngine.Mod/WindEngine.Mod.csproj') -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the mod SDK reference.' }
$modApi = Join-Path $sdk 'bin/WindEngine.Mod/release/WindEngine.Mod.dll'

function Build-CoinImage([string[]] $Options) {
    dotnet $csc /nologo /noconfig /nostdlib /optimize+ /deterministic+ /nowarn:1701 "/reference:$runtime" "/reference:$memory" "/reference:$modApi" @Options
    if ($LASTEXITCODE) { throw "Roslyn failed to build $($Options[-1])." }
}

$fixtures = [ordered]@{}
foreach ($framework in 'net10.0', 'net11.0') {
    $prefix = $framework.Substring(3) + '.'
    $pack = Get-ChildItem -LiteralPath $packRoot -Directory | Where-Object { $_.Name.StartsWith($prefix) } |
        Sort-Object { [version] ($_.Name -split '-')[0] } -Descending | Select-Object -First 1
    if (!$pack) { throw "Install the $framework reference pack." }
    $runtime = Join-Path $pack.FullName "ref/$framework/System.Runtime.dll"
    $memory = Join-Path $pack.FullName "ref/$framework/System.Memory.dll"
    $directory = [IO.Directory]::CreateDirectory((Join-Path $output "mods/$framework")).FullName
    $moduleName = 'CoinAwardRules.netmodule'
    $module = Join-Path $directory $moduleName
    $manifest = Join-Path $directory 'CoinAwards.dll'
    $define = if ($framework -eq 'net11.0') { 'NET11_0' } else { 'NET10_0' }
    Build-CoinImage @('/target:module', '/moduleassemblyname:CoinAwards', "/define:$define", "/out:$module", (Join-Path $PSScriptRoot 'CoinAwardRules.cs'))
    Build-CoinImage @('/target:library', "/addmodule:$module", "/out:$manifest", (Join-Path $PSScriptRoot 'CoinAwards.cs'))

    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($manifest))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        if (!$metadata.IsAssembly -or $metadata.AssemblyFiles.Count -ne 1 -or $metadata.GetAssemblyDefinition().HashAlgorithm -ne 'Sha1') {
            throw "Expected a manifest with one linked File row in $manifest."
        }
        $linked = $metadata.GetAssemblyFile(@($metadata.AssemblyFiles)[0])
        $hash = (Get-FileHash -LiteralPath $module -Algorithm SHA1).Hash
        if (!$linked.ContainsMetadata -or $metadata.GetString($linked.Name) -cne $moduleName -or
            [Convert]::ToHexString($metadata.GetBlobBytes($linked.HashValue)) -cne $hash) {
            throw "Manifest File row does not match $module."
        }
    } finally { $pe.Dispose() }

    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($module))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        if ($metadata.IsAssembly -or $metadata.GetString($metadata.GetModuleDefinition().Name) -cne $moduleName) {
            throw "Expected an IL module at $module."
        }
    } finally { $pe.Dispose() }

    $fixtures[$framework] = [ordered]@{
        entry = 'CoinAwards.dll'
        manifestSha256 = (Get-FileHash -LiteralPath $manifest).Hash
        module = $moduleName
        moduleSha256 = (Get-FileHash -LiteralPath $module).Hash
        bonus = if ($framework -eq 'net10.0') { 6 } else { 9 }
    }
}
$fixtures | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output 'fixtures.json')
Write-Output "Staged linked CoinGame packages in $output/mods."
