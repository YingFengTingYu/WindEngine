# ValueTuple contracts

The fixture builds for `net10.0` and `net11.0`. Each desktop CLR and WindEngine run receives the same guest DLL for that framework. The optional pinned LeanCLR run receives the `net10.0` DLL and checks the same stdout.

```powershell
./tests/WindEngine.Mod.Smoke/ValueTupleContracts/verify.ps1 -FrozenPackageManifest artifacts/mod-channels/package.json -CompareLeanClr
./tests/WindEngine.Mod.Smoke/ValueTupleContracts/verify.ps1 -CompareLeanClr
```

The frozen-package invocation validates the package hashes and checks that the runner uses the DLLs inside those packages. Pass `-Runner` to use a previously built Wind runner, `-OutputDirectory` to choose where the reports go, or `-StagePlayer` to emit the guest DLLs, adapters and x86 CLR output for replay. Each framework report includes the guest and Wind backend hashes and the selector results. Per-selector stdout and stderr logs sit beside the report.

The selectors exercise typed and boxed comparison, custom structural comparer arguments and call order, tuple construction and formatting, flattened indices, independent boxes for returned value types, and nested structural comparison across reference and value tuples. Hash observations compare values within one process, including the grouping and evaluation order of nested `Rest` hashes. The cases with zero-length or invalid `Rest` distinguish the formatting, indexing and hashing contracts.
