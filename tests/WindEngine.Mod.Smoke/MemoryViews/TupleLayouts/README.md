# ValueTuple managed layouts

The project builds ordinary `TupleLayouts.dll` executables for .NET 10 and .NET 11. Each runtime loads the same guest DLL for a given framework. `Arities`, `ScalarKinds`, and `NestedRest` print managed size, array stride, and marker offsets in declared field order. The offsets for floating-point values identify a distinctive byte in the IEEE representation. The other entries assert writable and read-only aliases, padding and neighboring field preservation, unaligned cross-element writes, reference rejection, and array retention across collection.

The recorded Windows x64 and x86 CLR layouts are in [layouts.json](layouts.json), alongside the pinned Windows x64 LeanCLR observations. For example, the CLR puts the `long` first in `ValueTuple<byte, long, byte>`. Its stride is 16 bytes on x64 and 12 bytes on x86. LeanCLR puts `Item1` first and uses a 24-byte stride. The same reference rejection and aliasing assertions pass on both CLRs and pinned LeanCLR.

## Run

Use PowerShell 7 and the .NET 11 SDK. The script looks for the .NET 10.0.15 and .NET 11.0.0 Windows x64 and x86 runtimes, the pinned LeanCLR runner and CoreLib in `artifacts/coreclr-contracts/archives`, and the frozen packages identified by `artifacts/mod-channels/package.json` in `artifacts/packages`.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/TupleLayouts/verify.ps1
```

The script builds a Wind runner from source and a runner from the frozen packages. It verifies the frozen package and runtime DLL hashes before running the comparison. Pass `-WindRunner` or `-FrozenRunner` to reuse a runner, or `-ReferenceOnly` to run the desktop, LeanCLR, and frozen comparisons. `-OutputDirectory` retains each run separately. `comparison.json` records the exact guest hashes and each engine's exit code, stdout, and log hashes.

The script stages `player-x64/cases.tsv` and `player-x86/cases.tsv` with guest DLLs, adapters, and expected desktop stdout beneath the output directory. Use the replay for the player's architecture. For the memory reward game, pass the corresponding TSV path to `--replay-cases`. Each staged `manifest.json` records the guest, adapter, and expectation hashes.
