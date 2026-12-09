# Original CoreCLR contracts in the Windows player

This supplementary run loads the original managed contract DLLs into the default mod interpreter of a published Windows NativeAOT player. Each selector gets a fresh process running ordinary `Hello.Mod.exe` with an empty argument list. The player's published verification manifests and flags have separate coverage.

The inventory comes from `CoreClrOracle/entry-scope.py --list` at LeanCLR revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c`. It covers 77 Smoke, 15 GC and 6 API selectors. The driver checks the hashes of the original PE files against the captured aggregate and verifies each callback's declaring assembly, method name and signature. The original fixtures are prepared by the existing CoreClrContracts workflow. Its MIT notice accompanies the local guest data. [LeanCLR source and license](https://github.com/focus-creative-games/leanclr/tree/9a8ce810b75da72cc0c0e55c2c21480f9287c64c)

The driver copies the executable, Lua, JavaScript, VB and F# mods into a temporary player directory. The published sample uses two fixed filenames for a C# mod package. Inside the copy, `mods/CSharpAwards/CSharpAwards.dll` holds the generated adapter, whose actual metadata identity is `Adapter`. The physical `MathNet.Numerics.dll` slot contains the unchanged `ManagedNet10.<suite>` assembly. Each receipt records both metadata identities and hashes, the exact source browser adapter hash and the native player's hash.

The adapter invokes the upstream method directly from `score.award.v1`. Only a normal return sets the completion flag and yields that selector's unique first score. Subsequent scoring calls see a different value. A passing receipt requires that first score, the repeat score plus the VB bonus, a successful unload and a clean process exit. A loader or runtime refusal retains the native process's original stderr. The varargs rejection case runs exclusively inside the mod interpreter.

## Replay

Use PowerShell 7, Python 3.11+ and the .NET 10 SDK. Supply the previously published player and a new output directory. The only local compilations build the managed data preparation tools.

```powershell
$test = 'tests/WindEngine.Mod.Smoke/NativeCoreClrContracts/verify.ps1'
& $test -RuntimeIdentifier win-x64 -PlayerDirectory artifacts/hello-mod-1e4cdd7154ea44a2902490af8eaa6abe/player -OutputDirectory artifacts/replay-coreclr/win-x64
& $test -RuntimeIdentifier win-x86 -PlayerDirectory artifacts/hello-mod-721baf3e31354b88ba492412a7ece661/player -OutputDirectory artifacts/replay-coreclr/win-x86
python tests/WindEngine.Mod.Smoke/NativeCoreClrContracts/compare.py artifacts/replay-coreclr artifacts/mod-conformance-fourth/browser-coreclr-contracts
```

`-SharedAdapterDirectory artifacts/mod-conformance-fourth/browser-coreclr-contracts` reuses prepared browser adapters. Otherwise the script regenerates them in an isolated directory using the frozen browser site's SDK template. `-Filter TestBasics` selects a single original entry. A complete capture can contain failed selectors. Inspect `cases.jsonl`, the individual logs and `summary.json` for outcomes.

## Fourth-package results

Windows x64 and x86 each recorded 80 passing selectors. Chromium recorded the same 80 selectors with the same underlying guest and source adapter bytes.

| Suite | Selected | Passed on each target | Default-player observations |
| --- | ---: | ---: | --- |
| Smoke | 77 | 73 | One unregistered native import, one argv0 assembly-name assertion and two layout pseudo-attribute assertions |
| GcContracts | 15 | 2 | Thirteen explicit garbage-collection refusals |
| ApiContracts | 6 | 5 | One explicit garbage-collection refusal |

The captured source executable SHA-256 values are `BDA3D554C4FD353FEB07CC038F55E73DF2715792ABBF0C264F398151CB09A3EE` for x64 and `6278A712F71216EB95F8D3E4C82B251E6F23ECA0405E07C2BAE9028379DD6F11` for x86. The observed source executable and six original mod files retained their hashes through both runs.

## Default and configured runs in the test player

The optional `IncludeExternalCoreClrContracts` build property adds a test entry point to Hello.Mod, Hello.Mod.Game and Web. The hosts execute the original fourth-package `leanclr.case` adapters through the same `ExternalCoreClrProbe`. Before applying any capability, the probe verifies the original assembly bytes, the Common dependency and the adapter pin for the requested selector. The host embeds that registry at build time.

After pin verification, the probe copies the adapter image and encodes the active `WindEngine.Mod` assembly version in its existing `AssemblyRef` row. The probe supplies the pinned guest and Common DLL images directly. The Windows receipts record the original `adapterSha256`, the `executionAdapterSha256`, and the `modSdkAssemblyVersion` and `adapterSdkVersionOffset` used to independently reconstruct the execution image. The four version fields contain eight bytes. [Metadata table offsets](https://learn.microsoft.com/en-us/dotnet/api/system.reflection.metadata.ecma335.metadatareaderextensions.gettablemetadataoffset?view=net-10.0)

The `default` profile runs all 98 entries. The `upstream-contracts` profile reruns the 18 known differences using exactly one setting for each selector. Fourteen use explicit GC, two enable layout pseudo-attribute projection, one accepts missing optional P/Invokes and one specifies the guest assembly filename as argv[0]. The varargs rejection case runs only in the default interpreter.

To build the managed Windows test host and replay against it, run these commands from the repository root. Set `$version` to an existing local NuGet package version.

```powershell
$out = 'artifacts/managed-external-coreclr'
dotnet build samples/Hello/examples/Hello.Mod -c Release -p:PublishAot=false -p:IncludeExternalCoreClrContracts=true "-p:WindEngineVersion=$version" --artifacts-path "$out/sdk" -o "$out/player"
& tests/WindEngine.Mod.Smoke/NativeCoreClrContracts/verify.ps1 -ProfileGate -ManagedOnly -RuntimeIdentifier win-x64 -PlayerDirectory "$out/player" -OutputDirectory "$out/results"
```

For native Windows, `samples/Hello/examples/Hello.Mod/verify.ps1 -Version $version -RuntimeIdentifier win-x64 -IncludeExternalCoreClrContracts` publishes once and runs both profiles. The equivalent x86 invocation uses `win-x86`. To reuse a published profile-enabled player, pass its directory to `NativeCoreClrContracts/verify.ps1 -ProfileGate`. Each receipt captures the method token, both PE hashes, profile, outcome and diagnostic. The gate checks that each expected default refusal or assertion produced its specific diagnostic, and that each configured call returned. The summary also records rejection of altered bytes, arbitrary profile names and grants for unlisted selectors.

The same gate accepts a Hello.Mod.Game player built with `-p:IncludeExternalCoreClrContracts=true`. Add `-p:IncludeDelegateReplay=true` when the published game will also run the delegate replays. If both executable names are present in the directory, `-PlayerExecutable Hello.Mod.Game.exe` selects the game explicitly.

```powershell
& tests/WindEngine.Mod.Smoke/NativeCoreClrContracts/verify.ps1 -ProfileGate -RuntimeIdentifier win-x64 `
    -PlayerDirectory $publishedGame -PlayerExecutable Hello.Mod.Game.exe `
    -SharedAdapterDirectory artifacts/mod-conformance-fourth/browser-coreclr-contracts `
    -OutputDirectory artifacts/replay-coreclr/game-win-x64
```
