#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $OutputDirectory,
    [switch] $UseAwardQueue,
    [switch] $UseNamedAwardQueue,
    [switch] $CheckRejectedReloads,
    [switch] $CheckModuleNames,
    [string] $ModApi,
    [ValidateSet('net10.0', 'net11.0')][string] $VisualBasicManifestFor,
    [ValidateSet('net10.0', 'net11.0')][string] $FSharpRulesFor
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/coins' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName

$version = (dotnet --version).Trim()
$sdkInfo = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdkInfo -notmatch '\[(.+)\]$') { throw "Could not locate .NET SDK $version." }
$sdkRoot = Join-Path $Matches[1] $version
$csc = Join-Path $sdkRoot 'Roslyn/bincore/csc.dll'
$packRoot = Join-Path (Split-Path $Matches[1] -Parent) 'packs/Microsoft.NETCore.App.Ref'

if ($ModApi) {
    $ModApi = (Resolve-Path -LiteralPath $ModApi).Path
} else {
    $sdk = Join-Path $output 'sdk'
    dotnet build (Join-Path $repo 'src/mod/WindEngine.Mod/WindEngine.Mod.csproj') -c Release -f net10.0 --artifacts-path $sdk --nologo -v:q
    if ($LASTEXITCODE) { throw 'Could not build the mod SDK reference.' }
    $ModApi = Join-Path $sdk 'bin/WindEngine.Mod/release_net10.0/WindEngine.Mod.dll'
}
$apiHash = (Get-FileHash -LiteralPath $ModApi).Hash

function Build-CoinImage([string[]] $Options) {
    dotnet $csc /nologo /noconfig /nostdlib /optimize+ /deterministic+ /nowarn:1701 "/reference:$runtime" "/reference:$memory" "/reference:$ModApi" @Options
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
    $numerics = Join-Path $pack.FullName "ref/$framework/System.Runtime.Numerics.dll"
    $directory = [IO.Directory]::CreateDirectory((Join-Path $output "mods/$framework")).FullName
    $moduleName = 'CoinAwardRules.netmodule'
    $module = Join-Path $directory $moduleName
    $manifest = Join-Path $directory 'CoinAwards.dll'
    $define = if ($framework -eq 'net11.0') { 'NET11_0' } else { 'NET10_0' }
    if ($framework -eq $FSharpRulesFor) {
        $fsharp = Join-Path $sdkRoot 'FSharp'
        $references = Get-ChildItem "$($pack.FullName)/ref/$framework/*.dll" | ForEach-Object { "-r:$($_.FullName)" }
        # F# signature data records both the source filename and the compiler's working directory.
        Push-Location -LiteralPath $PSScriptRoot
        try {
            dotnet "$fsharp/fsc.dll" --nologo --target:module --noframework --nocopyfsharpcore --targetprofile:netcore --optimize+ --deterministic+ `
                "--pathmap:$PSScriptRoot=/_/CoinGame" "--define:$define" "--out:$module" "-r:$fsharp/FSharp.Core.dll" "-r:$ModApi" @references CoinAwardRules.fs
            if ($LASTEXITCODE) { throw "F# failed to compile the $framework award module." }
        } finally { Pop-Location }
    } else {
        $moduleOptions = @('/target:module', '/moduleassemblyname:CoinAwards', "/define:$define", "/out:$module",
            "/reference:$numerics", (Join-Path $PSScriptRoot 'CoinAwardRules.cs'))
        if ($UseAwardQueue -or $CheckRejectedReloads -or $UseNamedAwardQueue) {
            $moduleOptions += '/define:QUEUED_AWARDS', "/reference:$($pack.FullName)/ref/$framework/System.Collections.dll", (Join-Path $PSScriptRoot 'CoinAwardQueue.cs')
        }
        if ($UseNamedAwardQueue) { $moduleOptions += '/define:NAMED_AWARD_QUEUE' }
        Build-CoinImage $moduleOptions
    }
    if ($framework -eq $VisualBasicManifestFor) {
        $vbc = Join-Path (Split-Path -Parent $csc) 'vbc.dll'
        $vbRuntime = Join-Path $pack.FullName "ref/$framework/Microsoft.VisualBasic.Core.dll"
        $vbImage = $manifest
        $defines = '_MYTYPE="Empty"'
        if ($CheckModuleNames) {
            # vbc derives the module scope from the output filename.
            $temporary = [IO.Directory]::CreateDirectory("$output/vb-$framework").FullName
            $vbImage = Join-Path $temporary 'CoinAwards.VB.dll'
            $defines += ',CHECK_MODULE_NAMES=True'
        }
        dotnet $vbc /nologo /noconfig /nostdlib /nosdkpath /target:library /optimize+ /deterministic+ "/define:$defines" `
            "/vbruntime:$vbRuntime" "/reference:$runtime" "/reference:$ModApi" "/addmodule:$module" "/out:$vbImage" "$PSScriptRoot/CoinAwards.vb"
        if ($LASTEXITCODE) { throw "Roslyn failed to link the $framework VB manifest." }
        if ($CheckModuleNames) { Copy-Item -LiteralPath $vbImage -Destination $manifest -Force }
    } else {
        $manifestOptions = @('/target:library', "/addmodule:$module", "/out:$manifest", (Join-Path $PSScriptRoot 'CoinAwards.cs'))
        if ($CheckModuleNames) { $manifestOptions += '/modulename:CoinAwards.Scope', '/define:CHECK_MODULE_NAMES' }
        Build-CoinImage $manifestOptions
    }
    if ($CheckRejectedReloads) {
        $rejected = [IO.Directory]::CreateDirectory((Join-Path $output "mods/rejected/$framework")).FullName
        Build-CoinImage @('/target:library', "/addmodule:$module", "/out:$rejected/CoinAwards.dll", (Join-Path $PSScriptRoot 'RejectedCoinAwards.cs'))
    }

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
        manifestLanguage = if ($framework -eq $VisualBasicManifestFor) { 'VB' } else { 'C#' }
        rulesLanguage = if ($framework -eq $FSharpRulesFor) { 'F#' } else { 'C#' }
        modApiSha256 = $apiHash
        manifestSha256 = (Get-FileHash -LiteralPath $manifest).Hash
        module = $moduleName
        moduleSha256 = (Get-FileHash -LiteralPath $module).Hash
        bonus = if ($framework -eq 'net10.0') { 6 } else { 9 }
    }
}
$fixtures | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output 'fixtures.json')
Write-Output "Staged linked CoinGame packages in $output/mods."
