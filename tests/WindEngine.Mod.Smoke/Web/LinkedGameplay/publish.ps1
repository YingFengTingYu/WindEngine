#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$SdkReceipt,
    [Parameter(Mandatory)][string]$BundleDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$player = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$project = Join-Path $PSScriptRoot '../Web.csproj'
$sdk = Get-Content -LiteralPath $SdkReceipt -Raw | ConvertFrom-Json
$sdkHash = (Get-FileHash -LiteralPath $SdkReceipt).Hash
$manifest = Get-Content -LiteralPath (Join-Path $BundleDirectory 'manifest.json') -Raw | ConvertFrom-Json
if ($manifest.linkedGameplay.windowsSdkManifestSha256 -and $manifest.linkedGameplay.windowsSdkManifestSha256 -cne $sdkHash) {
    throw 'The portable bundle was verified with a different Windows SDK receipt.'
}
$version = $sdk.version
if ($manifest.guestCapabilities -and ($manifest.guestCapabilities.sdkVersion -cne $version -or
    $manifest.guestCapabilities.sdkReceiptSha256 -cne $sdkHash)) {
    throw 'The guest capability transcripts were produced with a different SDK receipt.'
}
$packages = [ordered]@{}
foreach ($package in $sdk.packages) {
    $archive = Join-Path $repo "artifacts/packages/$($package.file)"
    $packages[$package.id] = (Get-FileHash -LiteralPath $archive).Hash
    if ($packages[$package.id] -cne $package.sha256) { throw "Archive $($package.id) differs from the frozen SDK receipt." }
}

$arguments = @($project, '-c', 'Release', '-m:1', '--nologo', '--artifacts-path', "$player/publish-sdk",
    "-p:WindEngineWebSiteDirectory=$player/site", "-p:ModPackageVersion=$Version", "-p:WindEngineVersion=$Version",
    "-p:Version=$Version", '-p:IncludeLinkedGameplay=true', '-p:IncludeDelegateReplay=true')
if ($manifest.hookCapabilities -or $manifest.guestCapabilities) {
    $arguments += '-p:IncludeLinkedCapabilities=true'
}
$arguments | Set-Content -LiteralPath "$player/publish-arguments.txt"
$emscripten = (dotnet msbuild $project '-p:Configuration=Release' '-getProperty:EmscriptenUpstreamBinPath').Trim()
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $emscripten)) { throw 'Emscripten path not found.' }
$previousPath = $env:PATH
$elapsed = [Diagnostics.Stopwatch]::StartNew()
try {
    $env:PATH = $emscripten + [IO.Path]::PathSeparator + $previousPath
    dotnet publish @arguments *> "$player/publish.log"
    $status = $LASTEXITCODE
} finally {
    $env:PATH = $previousPath
    $elapsed.Stop()
}
if ($status) {
    Get-Content -LiteralPath "$player/publish.log" -Tail 35
    throw "Browser NativeAOT LLVM publish failed with exit $status."
}
if (!(Select-String -LiteralPath "$player/publish.log" -Pattern 'LLVM compilation to IR finished' -Quiet)) {
    throw 'The publish log did not report NativeAOT LLVM compilation.'
}

$assetsFiles = @("$player/publish-sdk/obj/Web/project.assets.json", "$player/publish-sdk/obj/Gameplay/project.assets.json")
. (Join-Path $PSScriptRoot '../../LinkedModules/verify-restored-packages.ps1')
$restored = Get-VerifiedModPackageHashes $assetsFiles $version $packages

$wasm = Get-Item -LiteralPath "$player/site/runtime/wasm/bootsharp.wasm"
if (!(Test-Path -LiteralPath "$player/site/LinkedGameplay/replay.html") -or
    !(Test-Path -LiteralPath "$player/site/LinkedGameplay/linked-game.mjs")) {
    throw 'The linked CoinGame browser files were not published.'
}
$destination = [IO.Directory]::CreateDirectory("$player/site/LinkedGameplay/bundle").FullName
Get-ChildItem -LiteralPath $BundleDirectory | Copy-Item -Destination $destination -Recurse -Force
[ordered]@{
    exitCode = $status; version = $Version; elapsedMilliseconds = $elapsed.ElapsedMilliseconds
    target = 'browser-wasm'; compiler = 'NativeAOT-LLVM'; packages = $restored
    sdkManifestSha256 = $sdkHash
    bundleManifestSha256 = (Get-FileHash -LiteralPath "$destination/manifest.json").Hash
    dotNetPackageSha256 = $restored['WindEngine.Mod.DotNet']
    wasmSha256 = (Get-FileHash -LiteralPath $wasm.FullName).Hash; wasmBytes = $wasm.Length
} | ConvertTo-Json | Set-Content -LiteralPath "$player/publish.json"
Get-Content -LiteralPath "$player/publish.json"
