# LinkedList guest contracts

The fixture compiles executable guest DLLs for .NET 10 and .NET 11. The desktop CLR runs each selector directly. `WindRunner` invokes the same selector through its generated managed mod callback. The score queue exercises node insertion, cancellation, and collection. Other selectors cover detached nodes and validation, derived owners and equality comparers, reflected closed generic types, mutable structs and `ValueRef`, concrete and boxed enumerators, interface copies, and LINQ.

From the repository root, run PowerShell 7.4 or later with the .NET 11 SDK and both desktop runtimes and reference packs installed.

```powershell
$check = './tests/WindEngine.Mod.Smoke/LinkedListContracts/verify.ps1'
$x86 = 'C:/Program Files (x86)/dotnet/dotnet.exe'
& $check -X86Dotnet $x86 -StagePlayer
```

`-StagePlayer` writes `player/cases.tsv` for the Windows or browser `-AdditionalCases` option. The receipt records the executable guest hash, interpreter hash, matched cases, and desktop stdout hashes. Use `-Runner` to reuse a built interpreter and `-OutputDirectory` for a separate comparison.

Add `-CompareLeanClr` to run the .NET 10 guest in the pinned Core LeanCLR CLI. The shared [desktop oracle](../CoreClrOracle/README.md) documents the CLI and library assets. The receipt records two distinct observations for revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c`. Its LINQ case reaches `Reverse().ToArray()` before reporting `PlatformNotSupportedException`. Its non-generic `CopyTo` reports `ArgumentException` when copying `int` elements into a `uint[]` destination. The Windows CLR accepts that copy. Both runtimes preserve the first write when the subsequent element fails an array covariance check.

To reproduce the historical backend result, use `-FrozenPackageManifest` with the SDK receipt and `-AllowDifferences` to retain observations. This configuration verifies the loaded NuGet payload hashes. The package from `artifacts/mod-compat-20261204/package.json` throws while constructing a closed `LinkedList<T>` in each selector.
