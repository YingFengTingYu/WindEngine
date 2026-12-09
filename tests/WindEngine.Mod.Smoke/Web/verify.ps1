param([string]$Version, [switch]$SkipPublish, [switch]$IncludeMonoContracts, [switch]$IncludeCoreClrContracts,
    [switch]$IncludeStandaloneContracts, [switch]$IncludeExternalCoreClrContracts, [string]$RuntimeAsyncEvidence,
    [string]$DelegateEvidence, [string]$FrameworkMapDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$project = Join-Path $PSScriptRoot 'Web.csproj'
$site = Join-Path $PSScriptRoot 'bin/Release/site'
if ($RuntimeAsyncEvidence) {
    $recorded = Get-Content -Raw -LiteralPath (Join-Path $RuntimeAsyncEvidence 'results.json') | ConvertFrom-Json
    if (!$recorded.package -or ($Version -and $Version -ne $recorded.package)) {
        throw 'The Web player and desktop replay must use the same mod package version.'
    }
    $Version = $recorded.package
}
if ([bool]$DelegateEvidence -ne [bool]$FrameworkMapDirectory) {
    throw 'Provide both the x64 delegate comparison directory and the frozen CLR framework map replay directory.'
}
if ($DelegateEvidence) {
    $delegateMods = Join-Path $site 'mods/delegates'
    & (Join-Path $PSScriptRoot 'stage-delegates.ps1') -NativeX64Evidence $DelegateEvidence `
        -FrameworkMapDirectory $FrameworkMapDirectory -Destination $delegateMods
    $recorded = Get-Content -Raw -LiteralPath (Join-Path $delegateMods 'manifest.json') | ConvertFrom-Json
    if ($Version -and $Version -ne $recorded.package.version) {
        throw 'The Web and x64 players must use the same Mod package version.'
    }
    $Version = $recorded.package.version
}
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$versionArg = "-p:WindEngineVersion=$Version"
$sourceVersionArg = "-p:Version=$Version"
$monoArg = "-p:IncludeMonoContracts=$($IncludeMonoContracts.IsPresent)"
$coreArg = "-p:IncludeCoreClrContracts=$($IncludeCoreClrContracts.IsPresent)"
$standaloneArg = "-p:IncludeStandaloneContracts=$($IncludeStandaloneContracts.IsPresent)"
$externalArg = "-p:IncludeExternalCoreClrContracts=$($IncludeExternalCoreClrContracts.IsPresent)"
$replayArgs = @("-p:IncludeRuntimeAsyncContracts=$([bool]$RuntimeAsyncEvidence)",
    "-p:IncludeDelegateReplay=$([bool]$DelegateEvidence)")
if ($RuntimeAsyncEvidence -or $DelegateEvidence) {
    $replayArgs += "-p:ModPackageVersion=$Version"
}
function Invoke-Dotnet([string[]]$Arguments) {
    dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed." }
}

if (!$SkipPublish) {
    # The sample gameplay and external guest projects consume the public SDK and build package.
    $feed = New-Item -Type Directory -Force (Join-Path $repo 'artifacts/packages')
    foreach ($source in 'src/mod/WindEngine.Mod', 'tools/WindEngine.Mod.Build') {
        $id = Split-Path $source -Leaf
        if (!(Test-Path -LiteralPath (Join-Path $feed.FullName "$id.$Version.nupkg"))) {
            if ($RuntimeAsyncEvidence -or $DelegateEvidence) { throw "The browser replay requires the existing $id.$Version package." }
            Invoke-Dotnet @('pack', (Join-Path $repo $source), '-c', 'Release', "-p:Version=$Version", '-o', $feed.FullName)
        }
    }
    # The source-built player's SDK identity must match the NuGet SDK used to compile the guest DLLs.
    Invoke-Dotnet (@('restore', $project, '-p:Configuration=Release', $versionArg, $sourceVersionArg,
        $monoArg, $coreArg, $standaloneArg, $externalArg) + $replayArgs)
    $wasmTools = dotnet msbuild $project '-p:Configuration=Release' $versionArg $sourceVersionArg '-getProperty:EmscriptenUpstreamBinPath'
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath ($wasmTools.Trim()))) { throw 'Emscripten tools not found.' }
    $priorPath = $env:PATH
    try {
        $env:PATH = $wasmTools.Trim() + [IO.Path]::PathSeparator + $priorPath
        Invoke-Dotnet (@('publish', $project, '-c', 'Release', '--no-restore', $versionArg, $sourceVersionArg,
            $monoArg, $coreArg, $standaloneArg, $externalArg) + $replayArgs)
    }
    finally { $env:PATH = $priorPath }
}

# Build the managed DLLs after publishing the player so they can only enter through HTTP.
$sample = Join-Path $repo 'samples/Hello/examples/Hello.Mod'
$mods = New-Item -Type Directory -Force (Join-Path $site 'mods')
foreach ($guest in 'CSharpAwards', 'VisualBasicAwards') {
    $guestDir = Join-Path $sample "Guests/$guest"
    Invoke-Dotnet @('build', $guestDir, '-c', 'Release', $versionArg)
    $output = Join-Path $guestDir 'bin/Release/net10.0'
    Copy-Item -LiteralPath (Join-Path $output "$guest.dll") -Destination $mods.FullName
    if ($guest -eq 'CSharpAwards') {
        Copy-Item -LiteralPath (Join-Path $output 'MathNet.Numerics.dll'), (Join-Path $guestDir 'MathNet-LICENSE.md') -Destination $mods.FullName
    }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'mods/bonus.lua'), (Join-Path $sample 'mods/double.js') -Destination $mods.FullName
$gameMods = New-Item -Type Directory -Force (Join-Path $mods.FullName 'game')
$gameSample = Join-Path $repo 'samples/Hello/examples/Hello.Mod.Game/mods'
Copy-Item -LiteralPath (Join-Path $sample 'mods/bonus.lua'), (Join-Path $gameSample 'bonus-v2.lua'),
    (Join-Path $gameSample 'round.js'), (Join-Path $gameSample 'ungranted.js') -Destination $gameMods.FullName
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'index.html') -Destination $site
$semantics = Join-Path $repo 'tests/WindEngine.Mod.Smoke/Guests/VmSemantics'
$imports = Join-Path $repo 'tests/WindEngine.Mod.Smoke/Guests/NativeImports'
$libraryGuest = Join-Path $repo 'tests/WindEngine.Mod.Smoke/Guests/LibraryProfileGuest'
Invoke-Dotnet @('build', $libraryGuest, '-c', 'Release', $versionArg)
$libraryOutput = Join-Path $libraryGuest 'bin/Release/net10.0'
Copy-Item -LiteralPath (Join-Path $libraryOutput 'LibraryProfileGuest.dll'), (Join-Path $libraryOutput 'ImmutableRules.dll') -Destination $mods.FullName
Get-ChildItem -LiteralPath (Join-Path $libraryOutput 'profile') -File | Copy-Item -Destination $mods.FullName
Invoke-Dotnet @('build', $imports, '-c', 'Release', $versionArg)
Copy-Item -LiteralPath (Join-Path $imports 'bin/Release/net10.0/NativeImports.dll') -Destination $mods.FullName
Invoke-Dotnet @('build', $semantics, '-c', 'Release', $versionArg)
$fixture = Join-Path $semantics 'bin/Release/net10.0/VmSemantics.dll'
Copy-Item -LiteralPath $fixture -Destination $mods.FullName
# Derive reference values from the same fixture bytes on the desktop CLR.
Invoke-Dotnet @('run', '--file', (Join-Path $PSScriptRoot 'reference/ClrResults.cs'), '--', $fixture, (Join-Path $mods.FullName 'clr-results.json'))
& (Join-Path $PSScriptRoot '../Conformance/verify.ps1') -WebFixtures $mods.FullName -Version $Version -OutputDirectory (Join-Path $repo 'artifacts/leanclr-conformance/browser-reference')
$browserArgs = @()
if ($RuntimeAsyncEvidence) {
    $runtimeAsyncMods = Join-Path $mods.FullName 'runtime-async'
    & (Join-Path $PSScriptRoot 'stage-runtime-async.ps1') -NativeX64Evidence $RuntimeAsyncEvidence -Destination $runtimeAsyncMods
    $browserArgs += '--runtime-async-contracts'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'runtime-async.mjs') -Destination $site
}
if ($DelegateEvidence) {
    $browserArgs += '--delegate-replay'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'delegate-replay.mjs') -Destination $site
}
if ($IncludeStandaloneContracts) {
    & (Join-Path $PSScriptRoot '../StandaloneContracts/stage-player.ps1') -Version $Version -Destination (Join-Path $mods.FullName 'standalone')
    $browserArgs += '--standalone-contracts'
}
if ($IncludeMonoContracts) {
    & (Join-Path $PSScriptRoot '../Conformance/stage-mono-contracts.ps1') -Version $Version -Destination (Join-Path $mods.FullName 'mono')
    $browserArgs += '--mono-contracts'
}
if ($IncludeCoreClrContracts) {
    & (Join-Path $PSScriptRoot '../CoreClrContracts/verify.ps1') -Version $Version -StageDirectory (Join-Path $mods.FullName 'coreclr')
    $browserArgs += '--coreclr-contracts'
}
node (Join-Path $PSScriptRoot 'run-browser.mjs') @browserArgs
if ($LASTEXITCODE -ne 0) { throw 'Browser mod smoke test failed.' }
if ($IncludeExternalCoreClrContracts) {
    $wasm = (Get-FileHash -Algorithm SHA256 (Join-Path $site 'runtime/wasm/bootsharp.wasm')).Hash
    & (Join-Path $PSScriptRoot '../BrowserCoreClrContracts/verify-configured.ps1') -PublishedSite $site -OutputDirectory (Join-Path $repo "artifacts/browser-coreclr-profiles/$wasm")
}
