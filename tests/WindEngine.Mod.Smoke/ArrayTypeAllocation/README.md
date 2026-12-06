# Array allocation from an array type

The player DLL uses the three .NET 10 overloads of `Array.CreateInstanceFromArrayType`. It allocates arrays from runtime array types and writes reward data through standard array operations. The original LeanCLR `coreclr-minimal` interpreter at `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` implements this path in `Array_CreateInstance`. [LeanCLR allocation code](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/runtime/bcl/coreclr-net10/pinvokes/coreclr_qcall.cpp#L298) · [CoreLib overloads](https://learn.microsoft.com/en-us/dotnet/api/system.array.createinstancefromarraytype?view=net-10.0)

The same `net10.0` DLL ran on Windows x64 desktop CLR 10.0.15, original LeanCLR with CoreLib 10.0.8, and the managed WindEngine `ModSession` host with its default profile. The pre-change WindEngine build stopped at the unbound call in all nine entries. The current source matches the desktop observations in all nine entries, including ten invalid-argument checks. It uses the existing mod allocation limit and guest array storage. [Guest fixture](ArrayRewards.cs) · [Runtime binding](https://github.com/YingFengTingYu/ManagedILInterpreter/blob/5181aeb2b0c90f7dfcec426797517d5169371d6b/src/ManagedILInterpreter/BclArrayShape.cs)

| Observation | Desktop CLR and fixed WindEngine | Pinned LeanCLR |
| --- | --- | --- |
| Generic value-type vector | Length 2, writes 17, untouched value 0 | Same |
| Jagged vector | Correct type and null second inner array | Same |
| Zero-based matrix and empty vector | Correct dimensions and data | Same |
| Shifted matrix | Read at the assigned index returns 29. Second upper bound is 6 | Read returns 29. Second upper bound is −1 |
| Shifted rank-one array | Preserves the array type and reads 37. Upper bound is −2 | Preserves the array type and reads 37. Upper bound is 2 |
| Rank-one array type with zero lower bound | Allocates a vector and reads 41 | Preserves the supplied rank-one array type and reads 41 |
| Open generic element | `NotSupportedException` | Allocation succeeds |
| Invalid arguments | Ten exception types and parameter names match | Same |

## Reproduce

Use PowerShell 7 with the cached Windows x64 CLI and CoreLib described in the [LeanCLR setup](../CoreClrOracle/README.md). The harness builds a new guest DLL and managed WindEngine runner, launches each selector in a fresh process on each runtime, and writes stdout, stderr and the input and runtime hashes to `artifacts/array-type-allocation`.

```powershell
./tests/WindEngine.Mod.Smoke/ArrayTypeAllocation/verify.ps1
```

Pass `-FixtureRoot` to point at a separate oracle cache, `-LeanRun` for a local build of the same upstream revision, or `-WindRunner` to compare a previously built managed runner. The report records whether the supplied LeanCLR binary hash matches the cached executable.
