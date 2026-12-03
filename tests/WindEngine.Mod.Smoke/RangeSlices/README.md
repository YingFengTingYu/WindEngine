# Array range slices

The fixture builds the same C# source for `net10.0` and `net11.0`. Both guest DLLs use the ordinary compiler lowering for array slices and call `RuntimeHelpers.GetSubArray<T>` through a package-local generic method. Each public, parameterless `SliceCases` entry checks its result before writing a success line. [Fixture](SliceCases.cs) · [CoreCLR implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/RuntimeHelpers.cs#L21-L62)

| Entry | Behavior checked |
| --- | --- |
| `Slicing` | Nonzero and from-end bounds, omitted endpoints, whole and empty slices, exact-type empty array reuse |
| `Covariance` | Runtime type preservation for strings, guest references, jagged arrays, and signed/unsigned array aliases. Fresh covariant empty storage and assignment checks |
| `StructCopies` | Independent nested struct fields, preserved reference field identity, enums, and nullable struct elements |
| `IndexAndRange` | Constructors, defaults, factories, properties, offset tuple, boxed identity, equality, hashing, and formatting |
| `Activations` | Default construction through `Activator` and `GetUninitializedObject`, zero-initialized arrays, and constrained `IEquatable<T>` calls |
| `Validation` | Negative index, null array, reversed bounds, invalid from-end bounds, and out-of-bounds empty ranges with exception parameter names |

Desktop CLR and the current managed WindEngine host agree on all six entries for each framework target. The fixed Windows x64 NativeAOT player and the fixed managed runner reject all entries at their first unsupported `Index` or `Range` operation. Pinned LeanCLR runs the `net10.0` DLL. It reports `InvalidCastException` at the signed/unsigned array cast and `ArgumentException` at `GetUninitializedObject(typeof(Range))`. The other four entries pass. [LeanCLR setup](../CoreClrOracle/README.md)

## Replay

Use PowerShell 7, the .NET 11 SDK, and both desktop runtimes. The optional arguments replay the existing frozen player and LeanCLR images. The command records image hashes, outcomes, and separate stdout and stderr for each runtime.

```powershell
./tests/WindEngine.Mod.Smoke/RangeSlices/verify.ps1 `
    -FixedSdkDirectory artifacts/assembly-sdk-win-x64 `
    -LeanClrFixtureRoot artifacts/coreclr-contracts
```

The `artifacts/range-slices/sdk/bin/RangeSlices` directory contains the two compiled fixtures. Neither fixture requires a package dependency to execute a `SliceCases` entry.
