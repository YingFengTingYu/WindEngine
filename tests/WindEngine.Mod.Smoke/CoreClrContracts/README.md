# LeanCLR .NET 10 mod contracts

Each case invokes the same upstream guest DLL bytes in the WindEngine mod VM and an isolated desktop .NET 10 assembly load context. The Cecil adapter calls an individual upstream entry without changing its assertions. The engine case calls `Initialize()`, two `Tick(0.25f)` updates, then `Shutdown()`. The forged varargs cookie is exercised only inside the VM, where it has no corresponding process address.

## Run

From the repository root on Windows with PowerShell, Git and the .NET SDK, run the complete comparison and check each named observation against the committed snapshot.

```powershell
./tests/WindEngine.Mod.Smoke/CoreClrContracts/verify.ps1 -Check -OutputDirectory artifacts/coreclr-contracts/replay
```

After the source and binaries have been prepared, a filtered run reuses them. Give concurrent runs distinct output directories.

```powershell
$runner = 'tests/WindEngine.Mod.Smoke/CoreClrContracts/bin/Release/net10.0/CoreClrContracts.dll'
$inputs = 'artifacts/coreclr-contracts'
$baseline = 'tests/WindEngine.Mod.Smoke/CoreClrContracts/baseline.json'
dotnet $runner $inputs --filter InlineArray --output "$inputs/inline-official" --check $baseline
dotnet $runner $inputs --filter RunNet10SpanBinaryPrimitives --output "$inputs/span-official" --check $baseline
dotnet $runner $inputs --inline-fixture --output "$inputs/inline-guards"
dotnet $runner $inputs --runtime-fixture --output "$inputs/runtime-guards"
```

`cases.jsonl` records the runtime version, image hash, first exception from each execution, any missing input and the default-policy observation for the optional P/Invoke case. `baseline.json` pins the outcome and VM diagnostic for each method. For the three NKG entries that the baseline expects to reach the instruction limit, `--check` also accepts the VM's explicit deadline diagnostic. The receipt retains the original diagnostic. A changed result, including an improvement, requires review. To prepare a replacement without modifying the checked-in files, use `--snapshot artifacts/coreclr-contracts/replay/candidate.json` on a full run, then compare it with the tracked file. The tracked `aggregate.json` and `oracle-comparison.json` preserve the historical Windows x64 run and its guest and workload image hashes. Each replay writes its own `aggregate.json` to its output directory. [Per-case baseline](baseline.json) · [Recorded aggregate](aggregate.json)

## Programs and scope

To compare the historical .NET 10 groups using a packaged interpreter, run `./tests/WindEngine.Mod.Smoke/CoreClrContracts/legacy-matrix.ps1 -ModPackageVersion <version> -CompareLeanClr` with the version available in the configured NuGet feed.

| Upstream program | Entries | Execution |
| --- | ---: | --- |
| ApiContracts | 6 | Arrays, spans, collections, reflection, worker rejection and varargs |
| GcContracts | 15 | Real collections, weak keys, inline arrays of references, interior roots, finalizers and exception handling |
| Smoke | 81 | Individual test methods and four managed wrapper groups, including nested or overlapping coverage |
| GlobalizationContracts | 3 | Strings, scoped environment and an explicitly enabled guest invariant-culture profile |
| EngineContracts | 1 | Managed lifecycle with float arguments and persistent guest static state |
| NkgSmoke | 46 | Six standalone BCL or aggregate entries and forty entries with real workload assemblies |
| LegacyTests span regression | 1 | Pinned original byte/span test and original Assert compiled together as a small guest |

The optional P/Invoke test records default load rejection and then checks the upstream catchable `NotSupportedException` using the host's optional-import profile. The two Smoke tests that query layout pseudo-attributes record both the default policy and the opt-in LeanCLR-compatible metadata view. The guest receives its own DLL name for argv[0]. NKG workload cases receive a private in-memory file system. The runner explicitly enables GC, a null console writer, scoped environment variables and system information. The reference CLR retains the properties of its own process.

## Current managed baseline

After managed variable-argument support, a Windows x64 .NET 10.0.15 replay matched the baseline across the 153 entries. Wind completes 149 entries at five million instructions with a five-second deadline, and 152 entries at 50 million instructions with a 60-second deadline. The three NKG budget cases complete at the higher budget. `TestVarargsRejected` is the one expected difference at both budgets because its original assertion requires a valid managed call to fail.

## Historical results

Wind passed **150 of 153** upstream entries on Windows x64 with the five-million-instruction budget. Desktop .NET 10.0.15 and Wind both passed 139. Ten assertions passed on Wind and failed on the desktop runtime. The separate forged-cookie rejection ran in Wind. The three budget-limited entries belong to the NKG workload. [Run totals and image digests](aggregate.json)

The original `coreclr-minimal` Windows CLI with CoreLib 10.0.8 ran 150 of those entries on byte-identical guest and workload assemblies. Wind passed **all 133 upstream successes** and 14 of the 17 entries that failed in that CLI. Three failed on both. Outside the CLI comparison, Wind also passed the program lifecycle, the forged-cookie contract and the real TCP listener lifecycle. For the listener case, the runner records both the default denial and the outcome with a game grant for `127.0.0.1:5067`. [Upstream CLI results](../CoreClrOracle/README.md) · [Cross-runtime counts and individual Wind failures](oracle-comparison.json)

| Remaining NKG entries | First Wind diagnostic in this run |
| --- | --- |
| Full workload, core workload, diagnostics web debug | Per-callback budget of 5,000,000 interpreted instructions |

With the same DLLs, a budget of 50 million instructions and a 60-second deadline per callback, Wind passed **all 153 entries in one run**. The desktop runtime passed 140. Twelve upstream assertions expect runtime behavior that differs on the desktop CLR, including the two combined workloads that require dynamic code to be unavailable. Run `verify.ps1 -Check -ExtendedWorkloadBudget` for the full comparison at this budget. [Individual workload results](odin-runtime-report.md) · [Actual game and TCP replay](../LoopbackTcp/README.md)

The comparison verifies SHA-256 on seven guest DLLs and eight NKG DLLs and joins all 153 entries by suite, type and method. It writes the per-entry pairings and fails if any successful original CLI entry fails in Wind. Rebuilding a fixture with a different SDK can change its image hash and requires rerunning the original oracle on those bytes.

```powershell
./tests/WindEngine.Mod.Smoke/CoreClrContracts/compare-oracle.ps1 -ReportDirectory artifacts/coreclr-contracts/replay
```

The upstream `coreclr-minimal` tree records 98 checked native/Wasm entry groups for its Windows and Wasm builds and a separate 434/459 historical group result. Its member-level API inventory marks exact contracts validated, unsupported or pending. The 463 files under `src/tests/managed` have the same Git blob identities as those in the pinned `mono-minimal` revision. `legacy-matrix.ps1` runs the separate 459 .NET 10 historical selectors. See the upstream scope and the exact corpus before comparing counts. [Runtime development status](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/docs/coreclr-net10-development-status.md) · [API inventory](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/docs/coreclr-net10-api-coverage.md)

The separate `Benchmarks` suite runs the original workload DLL through three registered `BenchHostNative` callbacks. All 13 original workloads, 13 small inputs and the `Program.Main` text driver matched the desktop checksums on the subsequent managed source. Reflection invocation and default-context stream loading also have independent tests, including portable PDB source positions. Engine ABI failure and thread ownership, native AOT planning and code generation, and actual Godot or Unreal launches require their respective host harnesses. [Benchmark checksums](../BenchmarkContracts/README.md) · [Reflection invocation](../StandaloneContracts/README.md) · [Streamed symbols](../AssemblyStreams/PortablePdb/README.md)

## Real workload inputs

The pinned LeanCLR NKG script takes a neighboring NKG checkout and collects the sampler and Godot plane projects' build outputs. It does not specify a NKG commit. The fixture uses NKG `45c5ee7`, the last revision before dump saving moved to a background task. At that revision the original desktop test reads the completed dump synchronously and passes. The newer `94a445b` still contains the Godot sample, but the same desktop test fails because `lastDumpPath` is initially null. NKG subsequently removed that sample. [Upstream preparation script](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/scripts/dotnet10/nkg-smoke.ps1) · [Selected NKG revision](https://github.com/NKG-Studio/NKGGameFramework/tree/45c5ee75fec8dbeddaf2c617f7fcdecd90aa0329) · [Dump scheduling change](https://github.com/NKG-Studio/NKGGameFramework/commit/502f3707ae35f782f5466a5cbad20c4527ff5cf1)

`prepare-nkg.ps1` restores the pinned OdinSerializer submodule and UniTask 2.5.11 through the original NKG projects. It stages eight DLLs spanning NKG core, diagnostics, hosting, sampler, Godot adapter, the managed Godot sample, OdinSerializer and UniTask. The CLR resolves the same in-memory copies that WindEngine receives in its mod package. A missing workload DLL produces an explicit missing-input observation. The 153-case snapshot had all eight. [Workload notices](workload-notices.txt)

## Reading differences

- `both-pass` records successful completion of the original assertion body on both runtimes.
- `reference-diff` records a passing guest VM assertion and a failing desktop assertion. Observed desktop reasons include a real worker thread starting, CPU acceleration being available, JIT dynamic code being supported, different argv[0], a non-invariant culture, the invocation of a prepared method, and the platform loader reporting a missing native library.
- `vm-only-rejected` records a failed VM-only case. The pinned `TestVarargsRejected` stops at its first assertion because WindEngine now accepts a valid managed call with zero optional arguments. The TaskContracts runner separately verifies that default and forged handles still produce the original exceptions.
- `vm-gap` records a passing desktop assertion and a guest VM failure. For NKG this includes first unsupported BCL members reached through real application code. Each member and the affected entry are recorded together in the baseline.
- `both-fail` retains both diagnostics in the run log. NKG's aggregate methods can stop at the desktop dynamic-code check and a different downstream member in the VM. The two `StructLayoutAttribute` reflection assertions fail on the desktop reference runtime and default VM profile. Their selected pseudo-attribute configuration is recorded separately.
- `external-fixture` records missing input before either execution. A complete baseline cannot be recorded in this state.

The historical `RunArrayLoadElementAddress` group expects `ArrayTypeMismatchException` for an `ldelema` on a reinterpreted array of a different value type. WindEngine retains the original array identity and enforces this check. Running the unchanged historical guest on desktop .NET 10.0.15 returned the upstream assertion “no exception was thrown”. The inline fixture separately covers legal same-size value aliases, writes through them, array identity and the VM's checked element access.
