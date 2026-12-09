# LeanCLR standalone .NET 10 contracts

These three .NET 10 projects sit outside the historical LegacyTests, managed-net10 smoke programs and Mono suites. Each builds unchanged from the public LeanCLR `coreclr-minimal` commit `9a8ce810b75da72cc0c0e55c2c21480f9287c64c`. The pinned tree has no separate project named `UnitTests`. The upstream status describes .NET 10 BCL support as in development. [Upstream test inventory](https://github.com/focus-creative-games/leanclr/tree/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/tests) · [Branch status](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/README_EN.md)

Run from the repository root with PowerShell 7, Python 3 and the .NET 10 SDK.

```powershell
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -CompareLeanClr
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -Filter ReflectionMetadataTests
```

The first command downloads or reuses the pinned sources, projects and their MIT license, verifies SHA-256 and builds the guests once. Each process receives the same DLL. The runner reads selectors from the compiled metadata and runs every public static parameterless void method on the upstream Program type. It omits the aggregate `All` entry. Native-only fixtures that require a LeanCLR host calling convention are outside this inventory. The official interpreter comparison reuses the x64 Windows leanrun and .NET 10.0.8 BCL prepared by the existing legacy matrix. [Legacy oracle setup](../CoreClrContracts/legacy-matrix.ps1) · [Source hashes](sources.sha256)

`artifacts/standalone-contracts/results/cases.jsonl` contains the image hashes, process exit codes and diagnostics. Each entry gets a fresh process per runtime and a 30-second deadline. `summary.json` totals passing, failing, excluded and timed-out observations. A filtered run writes to its own directory. Use `-OutputDirectory` to preserve observations from different revisions.

## Initial Windows x64 comparison

| Upstream project | Selectors | Desktop CLR passed | Official LeanCLR passed | Wind VM passed | Wind VM with explicit GC passed |
| --- | ---: | ---: | ---: | ---: | ---: |
| ReflectionInvokeTests | 8 | 8 | 8 | 6 | 8 |
| ReflectionMetadataTests | 15 | 15 | 15 | 11 | 11 |
| StructMarshalTests | 24 | 23 of 23 executed | 24 | 1 | 1 |

The Wind runs differ only in the explicit-GC grant. Two byref reflection cases request collection while reference arguments are live. Upstream `FailureCleanup` checks LeanCLR's stronger guarantee that a failed structure overwrite preserves prior native-field ownership. Its desktop CLR observation is excluded. The case executed in LeanCLR and both Wind profiles. [Upstream marshalling scope](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/tests/struct-marshal/README.md)

Four metadata assertions exposed differences in closed, partially open and modified generic type names and `CustomAttributeData.Constructor`. The structure-marshalling fixtures exercised packing, explicit layouts, object and generic conversion, inline fields and nested strings. Wind passed the invalid-layout rejection and reported missing `Marshal.OffsetOf`, `StructureToPtr` or `PtrToStructure` on the other 23 entries. This snapshot used Wind DLL SHA-256 `0CA650707226D6BEA6D523FE7F11214CDEAE0D31D2EC3B5BE6E152F1387BE1C0`.

## Structure marshalling after implementation

The same 24 upstream selectors ran on x64 and x86 using Wind DLL SHA-256 `9A80F6D24F87615C305FD1C3AD6B30A6AFCD300AC793CE4EA477AC239941C508`. Both architectures passed 22 under the standard profile. The two remaining selectors explicitly call `GC.Collect`. With collection enabled, x86 passed all 24. On x64, 23 passed within the standard instruction and time limits. The remaining `Pressure` selector passed on both architectures with five million instructions and fifteen seconds. The test repeats string and fixed-array conversions 300 times. Desktop CLR passed all 23 entries applicable to its contract on each architecture. The official x64 LeanCLR interpreter passed all 24.

```powershell
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -Filter StructMarshalTests -CompareLeanClr
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -Filter Pressure -ExtendedBudget
$x86 = Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe'
./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -Filter StructMarshalTests -DotNetHost $x86 -OutputDirectory artifacts/standalone-contracts/marshal-x86
./tests/WindEngine.Mod.Smoke/StandaloneContracts/Edges/verify.ps1
```

The local edge fixture checks overlapping-field write order, independent struct copies, private constructors and updating an existing formatted object. Its VM-only cases verify the diagnostics for a short region and a released guest allocation.

## Optional player replay

Pass `-IncludeStandaloneContracts` to `samples/Hello/examples/Hello.Mod/verify.ps1` or `tests/WindEngine.Mod.Smoke/Web/verify.ps1`. A managed `Hello.Mod` built with `IncludeStandaloneContracts=true` also accepts `--standalone-contracts` to run just these eight entries. For a source-built managed replay, run the staging command below.

```powershell
./tests/WindEngine.Mod.Smoke/StandaloneContracts/stage-player.ps1 -Destination artifacts/player-standalone/mods/standalone -VerifyManaged
```

Each platform reads the same pinned guest DLLs, dispatch adapters and SHA-256 manifest for a given SDK and package version. The staging script prints the manifest digest. Chromium fetches four DLLs through HTTP and verifies each image before invoking the WASM player. The file-stream case additionally mounts the downloaded StreamFixture.dll as a read-only guest file. The stream suite embeds its original dependency, alternate image and portable PDB using LeanCLR's fixture builder.

| Suite | Upstream selectors | Granted capabilities |
| --- | --- | --- |
| ReflectionMetadataTests | ClosedGenericNames, AttributeMetadata | Standard limits |
| StructMarshalTests | ScalarConversions | Standard limits |
| StructMarshalTests | StringArrays | Explicit GC |
| StructMarshalTests | FailureCleanup | Five million instructions and fifteen seconds |
| AssemblyStreamTests | Symbols, ShortReads | Guest assembly streams |
| AssemblyStreamTests | FileStream | Guest assembly streams and a package file system containing StreamFixture.dll |


The reflection metadata fixes now pass all 15 selectors on the desktop CLR, upstream LeanCLR and Wind. To also run the original runtime type-system and packed-memory regression fixtures, add `-IncludeRuntimeFixtures -Filter RuntimeTypeContracts`. The third entry in that project checks the address identity and independent copy of an explicit-layout reference union using the original upstream type.


Use `./tests/WindEngine.Mod.Smoke/StandaloneContracts/verify.ps1 -CompareLeanClr -IncludeRuntimeFixtures -Check` for the full regression gate. It retains the default and explicit-GC results, then verifies all 47 original entries and three type-system probes under the extended budget.
