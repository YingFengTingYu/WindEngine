# DateTimeOffset cast contracts

`SemanticAliasing` finds the UTC ticks and offset fields from known byte values. It checks writes through a byte span, writes through a cast back to `DateTimeOffset`, writes through the original array, and reads through a read-only alias. The same assertions run on desktop .NET 10 and .NET 11, Wind, and pinned LeanCLR. The fixture uses valid dates throughout and verifies that byte writes retain any standalone padding and that replacing a nested date retains its surrounding fields and padding.

`DefaultLayout` prints the size and field positions for a standalone value and for a value inside two nested structs. The matrix compares Wind to the desktop layout for the corresponding architecture and records an independent LeanCLR expectation. [Expected output](layouts.json)

| Runtime | Value size | UTC ticks | Offset minutes | Nested size |
| --- | ---: | ---: | ---: | ---: |
| Desktop .NET and Wind x64 | 16 | 8 | 0 | 40 |
| Desktop .NET and Wind x86 | 12 | 4 | 0 | 24 |
| Pinned LeanCLR x64 | 16 | 0 | 8 | 40 |
| Chromium NativeAOT-LLVM (Chrome and Edge, Wasm32) | 16 | 8 | 0 | 40 |

The browser played the same .NET 10 and 11 guests. Both the standalone and nested byte positions matched the desktop x64 transcript. The Windows x86 transcript is preserved separately. Both browsers passed the writes through the aliased views. On Windows x64 NativeAOT, the regression also verifies that the interpreter copies the entire byte representation of a boxed value, including padding modified by the guest. [Windows game replay](../Gameplay/verify.ps1) · [Browser replay](../../Web/RuntimeOperations/README.md)

Run from the repository root with the .NET 11 SDK, x86 and x64 runtimes for .NET 10.0.15 and 11.0.0, and the cached LeanCLR baseline.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/DateTimeOffsets/verify.ps1
```

Use `-WindRunner` to replay an existing source or package runner, or `-ReferenceOnly` to run the desktop and LeanCLR checks. The script writes stdout, stderr, and `comparison.json` with the assembly hashes and process outcomes under `artifacts/mod-memory-views/datetimeoffsets`.
