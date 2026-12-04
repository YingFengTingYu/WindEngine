# Framework generic math contracts

The same managed guest DLL runs directly on the desktop CLR and through an ordinary Wind mod callback. Guest structs exercise both the default checked operator and an explicit checked implementation. The framework selectors cover addition, unchecked wrapping, checked overflow, a static property, a bit operation, parsing, and the mixed-type average from the .NET example. The guest binds `T.Parse` to a delegate and takes managed function pointers to `T.Parse` and `T.CreateChecked<short>`. Reflection checks assignability for `INumber<int>` and invokes the explicit static `Int32` implementation found through its interface map. [.NET generic math example](https://learn.microsoft.com/en-us/dotnet/standard/generics/math) · [CoreCLR checked addition tests](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/Int32Tests.GenericMath.cs#L11) · [CoreCLR binary integer tests](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Runtime/tests/System.Runtime.Tests/System/UInt32Tests.GenericMath.cs#L44)

Additional selectors use checked narrow and native integers, checked, saturating and truncating conversions, endian reads and tuple returns, parsing from strings and UTF-8 and UTF-16 spans, and floating-point rules for NaN and signed zero. The shared rounding fixture uses the exactly representable midpoint `-3.25`. In the desktop comparison, `-3.15` rounds to `-3.2` on .NET 10.0.15 and `-3.1` on .NET 11.0.0.

Run with PowerShell 7.4 or later, the .NET 11 SDK, and the .NET 10 and .NET 11 desktop runtimes and targeting packs.

```powershell
$check = './tests/WindEngine.Mod.Smoke/GenericMathContracts/verify.ps1'
$x86 = 'C:/Program Files (x86)/dotnet/dotnet.exe'
& $check -X86Dotnet $x86 -CompareLeanClr -StagePlayer
```

`-CompareLeanClr` uses the pinned Core LeanCLR CLI and libraries described in the [desktop oracle](../CoreClrOracle/README.md). Its original static interface dispatch test exercises guest-defined implementations. The receipt records LeanCLR outcomes separately from the desktop reference used for player replay. The pinned CLI invokes the checked conversion pointer and reports `ExecutionEngineException` for the two parser function-address cases. Its interface map requires an unavailable `VerifyInterfaceIsImplemented` invoker, and the floating-point case reaches an unavailable `Math.SinCos` invoker. [Original LeanCLR static dispatch test](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/tests/managed-net10/ManagedNet10.Smoke/Program.cs#L866)

The script records per-selector stdout, stderr and hashes in `artifacts/generic-math-contracts`. `-StagePlayer` writes `player/cases.tsv`, including both guest targets, for the Windows and browser `-AdditionalCases` input. Use `-Runner` to reuse a managed runner and `-AllowDifferences` to retain and stage observations from an older backend.
