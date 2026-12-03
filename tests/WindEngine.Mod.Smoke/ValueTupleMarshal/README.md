# ValueTuple native marshaling

The fixture checks `Marshal.SizeOf`, `Marshal.OffsetOf`, `StructureToPtr`, `PtrToStructure`, and `DestroyStructure` on empty, one-field and automatic-layout tuples. It also checks these tuple types as fields of sequential structures, including Boolean, string and nullable conversion. The nullable probe checks both present and absent values and the exact native bytes of the presence flag and payload. A byte immediately after each native extent verifies the write boundary. Wind interprets guest addresses as bounded VM-owned stack or heap regions.

Run on Windows with PowerShell 7, the .NET 11 SDK, and .NET 10.0.15 and 11.0.0 in both x64 and x86. The optional LeanCLR replay uses the checked interpreter and BCL from the existing oracle.

```powershell
./tests/WindEngine.Mod.Smoke/ValueTupleMarshal/verify.ps1 -LeanClrFixtureRoot artifacts/coreclr-contracts
```

Pass `-WindRunner` with the path to an existing `WindRunner.dll` to replay a packaged backend. The report records the runner path and the adjacent backend DLL hash.

CoreCLR 10 accepts the empty tuple and sequential envelopes whose tuple fields can be marshaled. A standalone closed generic tuple fails size and transfer requests. A single-field tuple can report its field offset when the field has a native representation. An embedded automatic-layout tuple produces `ArgumentException` for size or offset queries and `TypeLoadException` for transfer. When another sequential tuple wraps that automatic-layout field, the native descriptor reserves a byte for the inner field during layout and still rejects transfer. [Recorded outcomes](marshal.json)

CoreCLR 11.0.0 reports `BadImageFormatException` when transferring the string tuple envelope from either guest framework. The same .NET 10 guest round-trips its string on CoreCLR 10.0.15. The .NET 11 guest requires `System.Runtime` 11.0.0.0 and fails to load under CoreCLR 10. Wind uses the CoreCLR 10 behavior with both guests. The pinned LeanCLR rejects the one-field tuple offset and envelope cases and reports `ArgumentException` for the invalid nested transfers. [Comparison manifest](marshal.json) · [Pinned LeanCLR setup](../CoreClrOracle/README.md)
