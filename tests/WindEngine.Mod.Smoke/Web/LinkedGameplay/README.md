# Linked CoinGame in Chromium

Run from the repository root with PowerShell 7.4 or later, the .NET 11 SDK, the .NET 10 and .NET 11 desktop runtimes and targeting packs, the .NET 10 WASM tools, Node.js, Chrome, and Edge. Use the frozen SDK receipt and mod assets from the Windows x64 acceptance run so all players test the same inputs.

```powershell
$tests = 'tests/WindEngine.Mod.Smoke'
$web = "$tests/Web/LinkedGameplay"
$release = 'artifacts/mod-linked-modules'
$sdkReceipt = "$release/release.1/package.json"
$version = (Get-Content -LiteralPath $sdkReceipt -Raw | ConvertFrom-Json).version
$fixtures = "$release/coins-portable"
$browser = "$release/browser"

dotnet build "$tests/CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path "$browser/runner-sdk" "-p:ModPackageVersion=$version"
$runner = "$browser/runner-sdk/bin/WindRunner/release/WindRunner.dll"

$cases = @(
    'artifacts/mod-tuple-layouts/callbacks/boxed-final/player'
    'artifacts/mod-tuple-layouts/semantics/final-frozen/player'
    'artifacts/mod-tuple-layouts/extensions/player'
)
& "$web/stage.ps1" -FixtureDirectory $fixtures -WindRunner $runner -OutputDirectory "$browser/portable-bundle" -TupleCaseDirectories $cases
& "$web/publish.ps1" -SdkReceipt $sdkReceipt -BundleDirectory "$browser/portable-bundle" -OutputDirectory "$browser/player.1"
& "$web/verify.ps1" -PlayerDirectory "$browser/player.1" -OutputDirectory "$browser/verification.1"
```

If the inputs need rebuilding, [the coin stage script](../../LinkedModules/CoinGame/stage.ps1) compiles the two manifest DLLs and their linked netmodules. Feed those same outputs to the Windows and browser checks. The [callback](../../ValueTupleCallbacks/verify.ps1), [semantic](../../ValueTupleContracts/verify.ps1), and [extension](../../TupleExtensionContracts/verify.ps1) verifiers generate each case directory's `player/cases.tsv` when invoked with `-Runner $runner -OutputDirectory <directory> -StagePlayer`. The three paths in `$cases` refer to those `player` directories.

`publish.ps1` checks the hashes of the frozen NuGet archives and the packages actually restored by the player build. It publishes a static `site` directory. The browser retrieves the mod scripts, DLLs and netmodules over HTTP, validating each hash before it runs them. `verify.ps1` launches Chrome and Edge against the published index through the loopback server in [the Chromium replay runner](../RuntimeOperations/run.mjs). Set `-ChromePath` or `-EdgePath` for a custom browser installation. Rerun verification against the same site with:

```powershell
& "$web/verify.ps1" -PlayerDirectory "$browser/player.1" -OutputDirectory "$browser/replay.1"
```

The receipt compares both DLL replacement orders while Lua, JavaScript and linked C# share the scoring hook. It includes scores, 12 Canvas frame hashes and a PNG in each order, the Wasm32 native and interpreted tuple bytes, downloaded asset hashes and the browser process. The player verifies that dynamic code is disabled. The tuple check compares aligned, packed and two-row scoring layouts against code compiled into the same NativeAOT player.
