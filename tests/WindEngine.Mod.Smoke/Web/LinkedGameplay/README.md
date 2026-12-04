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

Each browser replay checks the normal award bar and all four wide score observations while the DLL is active. The page computes the expected balances and unsigned big-endian checkpoint bytes independently using JavaScript `BigInt`. The first balance after restoration and the following observations appear in `linkedGameplay.replays[].wideScores`.

To include failed DLL replacements, run the Windows verifier with `-CheckRejectedReloads`, then pass its `results.json` to `stage.ps1 -WindowsReceipt` alongside the same coin fixture directory. Staging takes the Lua and JavaScript files from the published Windows game, checks both manifest and module pairs against the receipt, and includes the two rejected manifests and four verified score transcripts. Publishing checks the SDK receipt hash before compiling. In each direction the recovery replay tries a missing module, a stale module and a throwing entry point, then loads a valid replacement. It checks 15 frames, seven saved balances and a final score of 320 against the Windows game and records a separate canvas PNG.

A Windows receipt produced with `-CheckJavaScriptReload` also stages the published `round-v2.js`. The recovery game loads this script between replacing the DLL and replacing Lua, then compares 16 frames and eight saved balances with Windows. The original 15-frame recovery remains available with a `-CheckRejectedReloads` receipt.

## Additional desktop CLR comparisons

Use `stage-contracts.ps1` on Windows to capture the numeric IL, raw module and framework reflection references and combine them with the MethodBodies and ResourceManager receipts. Both Windows architectures use their own desktop output. The browser list uses the 32-bit reference for width-sensitive cases and the invariant ResourceManager case.

```powershell
$work = "$browser/extra"
$resources = "$work/resources"
$x86 = 'C:/Program Files (x86)/dotnet/dotnet.exe'
& "$tests/MemberContracts/MethodBodies/verify.ps1" -Runner $runner -X86Dotnet $x86 -StagePlayer -OutputDirectory "$work/methods"
& "$tests/ResourceManagerContracts/verify.ps1" -OutputDirectory "$work/resource-verification"
& "$tests/ResourceManagerContracts/stage-player.ps1" -WindRunner $runner -VerificationDirectory "$work/resource-verification" -OutputDirectory $resources
& "$web/stage-contracts.ps1" -WindRunner $runner -MethodBodiesCases "$work/methods/player/cases.tsv" `
    -ResourceCases "$resources/cases.tsv" -BrowserResourceCases "$resources/invariant.tsv" -OutputDirectory "$work/cases"
& "$web/stage.ps1" -FixtureDirectory $fixtures -WindRunner $runner -OutputDirectory "$browser/portable-bundle" `
    -TupleCaseDirectories $cases -AdditionalCases "$work/cases/browser/cases.tsv"
```

Supply `x64/cases.tsv` or `x86/cases.tsv` from the same directory to the [Windows verifier](../../LinkedModules/Windows/README.md) with `-AdditionalCases`. The five TSV columns are case name, guest image, adapter image, replay profile (`default`, `gc`, or `framework-il`), and expected desktop stdout. Each subsequent column maps a package path to an input file, such as `fr/ResourceGuest.resources.dll=fr/ResourceGuest.resources.dll`. Input file paths are relative to the TSV. The browser checks hashes from the manifest and keeps package paths intact for the replay. Files with the same name under different package directories are fetched by content hash.

A `framework-il` row can specify `game-library=path/to/library.dll` after the required columns. The replay hashes the image, checks that the mod package cannot supply it as an ordinary DLL, then passes the same bytes as a game library. Rows that omit the field use `game-libraries/System.Collections.dll`.

For the reward queue replay, stage the coin fixtures with `-UseAwardQueue`. Pass the `player/cases.tsv` outputs from [LinkedListContracts](../../LinkedListContracts/README.md), [ActivatorArguments](../../ActivatorArguments/README.md), [GenericMathContracts](../../GenericMathContracts/README.md) and [FrameworkIlLibraries](../../FrameworkIlLibraries/README.md) together in the `-AdditionalCases` array. Only the framework IL case loads `game-libraries/System.Collections.dll` from beside its TSV as a game-supplied library. The player also tests loading those bytes as a mod file.

For `Half`, `Int128` and `UInt128`, also pass the [wide numeric guest](../../WideNumericContracts/README.md)'s `player/x86/cases.portable.tsv` in that array. Add `-IncludeWideLayout` to the bundle staging command to compare the native Wasm layout of a sequential row and a managed tuple with their layout in the external DLL. The browser receipt records the two sets of field offsets, array strides and byte markers in `linkedGameplay.layout.wide`.

`publish.ps1` checks the hashes of the frozen NuGet archives and the packages actually restored by the player build. It publishes a static `site` directory. The browser retrieves the mod scripts, DLLs and netmodules over HTTP, validating each hash before it runs them. `verify.ps1` launches Chrome and Edge against the published index through the loopback server in [the Chromium replay runner](../RuntimeOperations/run.mjs). Set `-ChromePath` or `-EdgePath` for a custom browser installation. Rerun verification against the same site with:

```powershell
& "$web/verify.ps1" -PlayerDirectory "$browser/player.1" -OutputDirectory "$browser/replay.1"
```

The receipt compares both DLL replacement orders while Lua, JavaScript and linked C# share the scoring hook. It includes scores, 12 Canvas frame hashes and a PNG in each order, the Wasm32 native and interpreted tuple bytes, downloaded asset hashes and the browser process. The player verifies that dynamic code is disabled. The tuple check compares aligned, packed and two-row scoring layouts against code compiled into the same NativeAOT player.

To include the reference, structure, async result, SharpZipLib, variable-argument and load-context probes, stage them into the same bundle before publishing. Use the guest files and transcripts from the Windows x64 NativeAOT acceptance run for that SDK. The [guest fixture instructions](GuestContracts/README.md) show how to build the guest DLL and generate the Windows reference output.

```powershell
$sdkAcceptance = 'artifacts/mod-sdk-native-validation-20261204-9'
$bundle = "$browser/portable-bundle"
$sharpZipPackages = 'artifacts/mod-sharpzip-rules/replay'
& "$web/stage-hook-capabilities.ps1" -BundleDirectory $bundle -ReferenceGuest "$sdkAcceptance/fixtures/refs/EvidenceRefGuest.dll" -StructFixtureDirectory "$sdkAcceptance/fixtures"
$manifest = Get-Content -LiteralPath "$bundle/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
$manifest.guestCapabilities = & "$web/stage-guest-capabilities.ps1" -SdkDirectory $sdkAcceptance -SharpZipDirectory $sharpZipPackages -OutputDirectory $bundle
$manifest | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath "$bundle/manifest.json" -Encoding utf8
& "$web/publish.ps1" -SdkReceipt "$sdkAcceptance/sdk.json" -BundleDirectory $bundle -OutputDirectory "$browser/player"
& "$web/verify.ps1" -PlayerDirectory "$browser/player" -OutputDirectory "$browser/verification"
```
