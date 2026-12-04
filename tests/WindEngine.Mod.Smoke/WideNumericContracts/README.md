# Wide numeric DLL contracts

The dual-target guest DLL exercises `Half`, `Int128`, and `UInt128` through direct and generic operators, checked arithmetic, conversions and managed function pointers. Selectors compare signed zero, NaN payloads, round-to-even ties, decimal and hexadecimal text, UTF-8 and UTF-16 parsing and formatting, big- and little-endian reads and writes, short buffers, and aliased span reversal. Separate selectors verify reflection invocation, interface maps, boxing and unboxing, typed and reflected arrays, byte aliases, sequential fields, and managed `ValueTuple` offsets and stride.

Run with PowerShell 7.4, the .NET 11 SDK, and the Windows x64 and x86 .NET 10.0.15 and .NET 11.0.0 runtimes. `-CompareLeanClr` uses the pinned Core LeanCLR CLI and BCL for the .NET 10 x64 guest. [Oracle preparation](../CoreClrOracle/README.md)

```powershell
$check = './tests/WindEngine.Mod.Smoke/WideNumericContracts/verify.ps1'
& $check -CompareLeanClr -StagePlayer
& $check -Runner artifacts/mod-collections-20261204/runner/bin/WindRunner/release/WindRunner.dll `
    -CompareLeanClr -AllowDifferences -OutputDirectory artifacts/wide-numeric-contracts/frozen
```

The script runs each target on its desktop CLR and interprets the same DLL with the runner's configured BCL. `-Cases` selects a subset for focused diagnostics. `comparison.json` records each matrix result, LeanCLR differences, guest and runner hashes, and which desktop output changes with the target framework or host width. In the desktop runs with the two pinned runtime versions, both frameworks produced identical stdout for these selectors. `WideNativeLayout` depends on pointer size. Its tuple has a 48-byte stride on x64 and a 32-byte stride on x86. `WideTupleLayout`, which contains no native-width fields, has a 64-byte stride and the same field offsets on both architectures.

The `0.1.0-mod.compat.20261204.2` runner matched none of the 26 selectors on either architecture or guest target. Pinned LeanCLR matched 20 of 26 .NET 10 x64 selectors. It reported unavailable runtime invokers in `HalfGeneric` and `WideInterfaceMap`, and reported `PlatformNotSupportedException` at `Unsafe.Unbox<Int128>` in `WideBoxing`. Its three layout methods completed and printed different managed field offsets.

`-StagePlayer` writes `player/x64/cases.tsv` and `player/x86/cases.tsv` for the Windows player's `--replay-cases` argument. For browser replay, use `player/x86/cases.portable.tsv`, which includes selectors with identical observations on the two Windows architectures. The staged DLLs, adapters and desktop output are hashed in each architecture's `manifest.json`.
