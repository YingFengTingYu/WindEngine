# Marshaled field offsets

On Windows x64, Wind, desktop .NET 10 and the fixed LeanCLR CLI agreed on the sizes of 13 types and offsets of 39 fields in the upstream `StructMarshalTests.dll`. These include packed and explicit layouts, inherited formatted classes, inline strings and arrays, fixed buffers, Unicode characters, boolean encodings and UTF-8 string pointer fields. Each runtime also ran the original `PlainLayout`, `Packing` and `ScalarConversions` selectors to completion. [Raw observations, image hashes and exit codes](observations.json)

Wind and desktop CLR produced identical output on all 25 lines of the additional metadata probe. Both report offset 1 for a field of the supplementary closed generic `Holder<int>`. LeanCLR/CoreLib 10.0.8 threw `ArgumentException` in that check. The six supplementary argument and inheritance checks run on Wind and desktop. The initial upstream worker exited before reporting its null field-name result, so that call is excluded from the repeatable upstream comparison.

Prepare the pinned guest DLL and native CLI with the adjacent StandaloneContracts setup, then run the PowerShell 7 script from the repository root. The script builds a managed observation program, compares the three runtimes and runs the three original selectors directly. Evidence is written to `artifacts/standalone-contracts/field-layout`. [Pinned guest preparation](../StandaloneContracts/verify.ps1)

```powershell
./tests/WindEngine.Mod.Smoke/MarshalLayout/verify.ps1
```
