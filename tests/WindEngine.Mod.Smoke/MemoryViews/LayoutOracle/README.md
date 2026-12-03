# Managed byte layout oracle

The same `LayoutOracle.dll` ran on desktop .NET 10.0.15 and the pinned Windows x64 LeanCLR runner. `Observe` prints the total byte length and the position of each field marker. The mixed tuple occupies 16 bytes on desktop and 24 on LeanCLR. `DateTimeOffset` occupies 16 on both, with the offset minutes at byte 0 on desktop and byte 8 on LeanCLR. Embedding `DateTimeOffset` in a sequential guest struct preserves each runtime's field order. These observations describe the two Windows x64 runtimes in the test. [Desktop stdout](desktop.txt) · [LeanCLR stdout](leanclr.txt) · [Reference hashes](reference.json)

`FixedValues` checks `Index`, `Range`, and `Rune` inside nested structs. It updates the backing bytes and typed fields in both directions and verifies that a typed field write preserves neighboring bytes and padding. `DecimalRaw` sets and clears reserved decimal flag bits through a byte span and checks that the view preserves the intermediate bytes.

Run from the repository root with .NET 10.0.15 and the pinned LeanCLR archive available.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/LayoutOracle/verify.ps1
```

Pass `-WindRunner` with a `WindRunner.dll` path to run all three cases in Wind on Windows x64. The script verifies the pinned executable and CoreLib hashes, then writes stdout, stderr, and `comparison.json` beneath `artifacts/mod-memory-views/layout-oracle`. The Wind comparison uses desktop CLR field positions for `Observe`. The report also records LeanCLR's separate layout and the hash of the rebuilt guest.
