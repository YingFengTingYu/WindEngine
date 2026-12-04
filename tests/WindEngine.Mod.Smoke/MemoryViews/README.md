# Memory view contracts

The fixture builds ordinary `MemoryViews.dll` executables for .NET 10 and .NET 11. Desktop CLR and Wind execute the same assembly for each framework. Pinned LeanCLR also executes the .NET 10 assembly when its runtime fixtures are provided. Each entry asserts its contract before printing a single success marker.

The cast entries exercise both `MemoryMarshal.Cast` overloads on sliced array storage, stack allocation, and read-only string storage. They check byte offsets, nested aliases, writes that cross source element boundaries, sequential struct padding, partial source elements, nested reference rejection, storage retention through collection, and the `Guid`, `DateTime`, and `TimeSpan` layouts. The expected byte order is little-endian.

The tuple entries cover field address identity across typed and byte views, signed `Unsafe.ByteOffset` results, and padding after partial and typed writes. The nullable case checks boxing, both `GetValueOrDefault` overloads, and payload retention while the presence flag is clear. Wind requires existing byte storage to expose an individual nullable value as bytes. Standalone nullable locals and array elements use typed slots that hold the underlying value or null.

The memory entries exercise mutable and read-only array views, string-backed characters, guest structs and reference identities, covariance, signed and unsigned primitive array aliases, constructors, implicit conversions, `Index` and `Range`, default and null inputs, bounds and exception parameters, overlapping copies, view equality, and retention across collection and `Task.Yield()`. `ByteMemoryControl` and `ByteSpanControl` carry forward the controls from the original loopback probe.

The Numerics library regressions cover native integer limits, `AsSpan` on array and string ranges, writable trim results, search indices relative to slices, and a guest type with directional equality. A format-provider probe checks which provider was called and whether the group sizes array can be changed independently. Use the CoreCLR oracle with the appropriate .NET 10 or .NET 11 guest and an x64 or x86 host.

```powershell
& ./tests/WindEngine.Mod.Smoke/CoreClrOracle/compare-guest.ps1 -Guest $guest -GuestType MemoryViews -Runner $runner `
    -Cases NativeIntegerLimits,SpanArrayRanges,SpanTrimAliases,SpanSearchIndices,SpanEqualityDirection,NumericFormatProviders `
    -ClrHost $dotnet -OutputDirectory $outputDirectory
```

## Run

The default comparison builds the source runner. Run it from the repository root with the .NET 11 SDK and the .NET 10 and .NET 11 runtimes installed.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/verify.ps1
```

Pass `-WindRunner` to use an existing `WindRunner.dll`. The following invocation includes the cached pinned LeanCLR and frozen Binder backend.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/verify.ps1 `
    -WindRunner artifacts/mod-memory-views/contracts/runner-sdk/bin/WindRunner/release/WindRunner.dll `
    -GuestArtifactsDirectory artifacts/mod-memory-views/contracts/guest-sdk `
    -LeanClrFixtureRoot artifacts/coreclr-contracts `
    -FrozenRunner artifacts/mod-reflection-binder/runner-sdk/bin/WindRunner/release/WindRunner.dll
```

`-GuestArtifactsDirectory` reuses both guest DLLs from an earlier build so all replays can share the same image hashes. The script checks the LeanCLR CLI and CoreLib hashes against the upstream baseline. Pinned LeanCLR throws `System.InvalidCastException` in `PrimitiveArrayAliases` when a `uint[]` is viewed as an `int[]`. The script records that discrepancy and compares Wind with desktop CLR for that entry. It also checks the frozen Wind backend hash and expects the frozen run to pass `ByteSpanControl` and report a memory API fault for each other entry. Use `-ReferenceOnly` in place of `-WindRunner` to run just the reference and baseline comparisons. Full stdout, stderr, and `comparison.json` are written beneath `artifacts/mod-memory-views/contracts` by default. Use `-OutputDirectory` to retain separate runs.
