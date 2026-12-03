# LeanCLR .NET 10 benchmark checksums

Run the managed smoke comparison from the repository root with PowerShell 7 and the .NET 10 SDK.

```powershell
./tests/WindEngine.Mod.Smoke/BenchmarkContracts/verify.ps1
```

The script checks both upstream source files against pinned SHA-256 hashes, builds the original project, and gives the desktop CLR and the Wind mod backend the same PE bytes. The desktop oracle reads the case names, iteration counts and full checksums from the original `Program.RunAllText`. The interpreted package contains that DLL and a separate managed adapter with ordinary `[ModCallback]` hooks. The adapter calls methods inside its package through `ModSession` and `ModDispatch`. [Upstream managed project](https://github.com/focus-creative-games/leanclr/tree/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/tests/managed-net10/ManagedNet10.Benchmarks)

| Path through original guest code | Default comparison | `-Full` comparison |
| --- | --- | --- |
| `AotBenchmarkHost.RunOne` | All 13 kernels, each with 257 iterations except nested array traversal with 17 rounds. The oracle calls each original CLR kernel with the same input. | Same |
| `AotBenchmarkHost.Run<Name>` | `RunParseAndFormatNumbers` at its original 25,000 iterations | All 13 original entry points, at their original workloads |
| `Program.Main → RunAll → RunAllText` | An explicitly supplied command line selects `ParseAndFormatNumbers`. The adapter captures the original header and result line through the mod's private console. | Same |

The individual `Run<Name>` methods are the entries listed by LeanCLR's performance driver. Each runs its original warmup and timed kernel. They reach three `InternalCall` declarations on `ManagedNet10.Benchmarks.BenchHostNative`. The test grants the assembly identity, method and typed signature of each call through `DotNetModImport.InternalCall` and supplies the implementation via `ModSession.GameApi`. The adapter invokes the original header declaration once for the individual entries. The host requires two timestamp calls per result, validates the four typed fields passed to `WriteBenchmark` and checks the 64-bit elapsed subtraction with deterministic nanosecond ticks. The text path validates the protocol and parses the elapsed-time field. Compatibility is judged by exact names, iteration counts and 64-bit workload checksums. [LeanCLR performance driver](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/scripts/dotnet10/perf-bench.ps1), [original host ABI](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/runtime/bcl/coreclr-net10/icalls/internal_call_stubs.cpp)

```powershell
./tests/WindEngine.Mod.Smoke/BenchmarkContracts/verify.ps1 -Full
./tests/WindEngine.Mod.Smoke/BenchmarkContracts/verify.ps1 -PackageVersion 0.0.0-local.gaea9d9fc83a645ef8a7693e3a741e17f
```

Each run writes `artifacts/benchmark-contracts/<source-or-version>/<smoke-or-full>/checksums.json` with the upstream revision, PE hash, runtime version, per-case CLR and VM checksums, and any failures. A mismatch writes its diagnostic and causes a nonzero exit after the remaining cases finish. After the checksum comparison succeeds, the runner also checks scalar `StringBuilder.Append` under `fr-FR` and the VM's invariant profile, null strings, platform newlines, and atomic rejection at the mod's one-million-character limit.

The fourth-batch package shown above produced 13 of 15 matching smoke checksums. It reached missing `StringBuilder.Append(Int32)` in `StringBuilderBuild` and `AppendLine(String)` in the managed text driver. The subsequent source passed all 27 full comparisons on desktop .NET 10.0.15 with guest PE SHA-256 `4B581AD8BDCC3D3C09E4ACDF5AE777A868B03D45229DE904287CBCE6C115F558`. Reference values at original iteration counts include 350,695 for `StringBuilderBuild`, 273,495,856 for `ParseAndFormatNumbers`, and 3,875,031,482,032 for `VirtualDispatch`.
