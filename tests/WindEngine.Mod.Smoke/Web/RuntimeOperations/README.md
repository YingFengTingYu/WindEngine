# Chromium runtime-operation replay

Run from the repository root with PowerShell 7, the .NET 11 SDK, the x86 .NET 10.0.15 and .NET 11.0.0 runtimes, Node.js and Chromium. Set `WIND_BROWSER_BINARY` to use a specific Chromium executable.

The replay checks LINQ set operators and array slices in .NET 10 and .NET 11 guests, plus integer-to-floating-point conversions and module globals, against stdout from the desktop x86 CLR. Each selector is dispatched by a managed adapter over a real guest DLL. The private dependency cases pass a second guest DLL to the published player. A bundled gameplay comparison runs the Lua and JavaScript scripts and swaps the external .NET 10 and .NET 11 reward DLLs in both orders. It compares the score logs and all 11 framebuffer hashes against the same browser player's baseline.

## Prepare fixtures and replay an existing site

For the reflection binder suite, run the [BinderContracts verifier](../../BinderContracts/verify.ps1) with `-Runner`, `-OutputDirectory`, and `-BrowserBundle`. The bundle contains both target frameworks and the x86 desktop CLR output for each selector. Use `stage-game.ps1` below with a CoinGame replay built with `-UseAwardBinder`, then run `run.mjs` on the published site. The verifier accepts `-ExistingFixtures` pointing at a previous verifier output to reuse the identical DLLs on another Windows player.

The commands use outputs from the recorded runtime-operations work and its managed CoinGame replay. Pass a different matching SDK runner, managed game comparison or site as needed. The four desktop operations and the read-only RVA operation run on the same module globals DLLs throughout the comparison.

```powershell
$replay = 'tests/WindEngine.Mod.Smoke/Web/RuntimeOperations'
$desktop = 'artifacts/mod-runtime-operations'
$out = 'artifacts/browser-sdk-contracts'
$version = (Get-Content "$desktop/version.txt" -Raw).Trim()
$guests = @{
    'LinqSetOperators-net10.0' = 'artifacts/linq-set-queries/sdk/bin/LinqSetOperators/release/LinqSetOperators.dll'
    'LinqSetOperators-net11.0' = 'artifacts/linq-set-queries/guest11/bin/LinqSetOperators/release/LinqSetOperators.dll'
    'NumericConversions' = 'artifacts/numeric-conversions/source/sdk/bin/NumericConversions/release/NumericConversions.dll'
    'RangeSlices-net10.0' = 'artifacts/range-slices/sdk/bin/RangeSlices/release_net10.0/RangeSlices.dll'
    'RangeSlices-net11.0' = 'artifacts/range-slices/sdk/bin/RangeSlices/release_net11.0/RangeSlices.dll'
}

& "$replay/prepare.ps1" -Runner "$desktop/runner-sdk/bin/WindRunner/release/WindRunner.dll" `
    -OutputDirectory "$out/runtime-bundle-final" -GlobalFixtureDirectory artifacts/module-global-members-final -GuestImages $guests
& "$replay/stage-game.ps1" -BundleDirectory "$out/runtime-bundle-final" -PlayerDirectory "$desktop/player" `
    -RewardGuestDirectory "$desktop/reward-pools/guests" `
    -DesktopComparison "$desktop/reward-pools/managed-source/comparison.json"
node "$replay/run.mjs" "$out/runtime-player/site" "$out/runtime-bundle-final" "$out/runtime-results-final" $version
```

`-GuestImages` uses the exact fixture DLLs from the Windows replay. Leave it out to compile guests from the current source. The receipt records the package, WASM and fixture hashes, the real Chromium process and per-selector outputs. The runner serves the original published site and replay inputs over loopback HTTP. Use `baseline` after the version to retain differences from an older published site. Old players with a `runConformance` export can call cases that supply a private DLL. The baseline records their return or thrown exception when the export supplies no stdout.

## Replay memory views and array data references

Build `MemoryViews.csproj` and `ArrayDataReferences.csproj` in Release with `--artifacts-path`. Pass those SDK directories and the existing `WindRunner.dll` to the memory-view staging script. The bundle contains the same guest DLLs, callbacks, and x86 CLR stdout for Web and Windows replay. The collection cases use the browser export that enables explicit garbage collection.

```powershell
$memory = 'tests/WindEngine.Mod.Smoke/MemoryViews'
& "$memory/stage-player.ps1" -Runner $runner -MemoryViewsSdk $memorySdk `
    -ArrayDataReferencesSdk $arrayDataSdk -OutputDirectory "$out/memory-bundle"
node "$replay/run.mjs" "$publish/site" "$out/memory-bundle" "$out/memory-results" $version
```

## Publish the test player once

Use the SDK version from the local NuGet feed and publish the Web smoke project with its optional delegate replay enabled. The output directory is independent of the regular Web smoke site. The command below also enables the external CoreCLR test entry point used by the published verification build.

```powershell
$project = 'tests/WindEngine.Mod.Smoke/Web/Web.csproj'
$publish = Join-Path (Get-Location) "$out/runtime-player"
$wasmTools = (dotnet msbuild $project '-p:Configuration=Release' '-getProperty:EmscriptenUpstreamBinPath').Trim()
$previousPath = $env:PATH
try {
    $env:PATH = $wasmTools + [IO.Path]::PathSeparator + $previousPath
    dotnet publish $project -c Release -m:1 --artifacts-path "$publish/publish-sdk" `
        "-p:WindEngineWebSiteDirectory=$publish/site" "-p:ModPackageVersion=$version" `
        "-p:WindEngineVersion=$version" "-p:Version=$version" -p:IncludeDelegateReplay=true `
        -p:IncludeExternalCoreClrContracts=true
} finally {
    $env:PATH = $previousPath
}
```
