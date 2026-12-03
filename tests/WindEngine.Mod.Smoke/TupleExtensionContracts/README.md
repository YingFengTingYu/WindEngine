# TupleExtensions contracts

`verify.ps1` generates C# selectors that statically call every public `TupleExtensions.Deconstruct`, `ToValueTuple`, and `ToTuple` overload from one through 21 items. Each selector reads or prints every element, including those beyond the first and second `Rest` links. Four handwritten selectors exercise guest struct copies, overridden `ITuple` members on subclasses, aliased `out` arguments, and null receivers.

```powershell
./tests/WindEngine.Mod.Smoke/TupleExtensionContracts/verify.ps1 `
    -Runner artifacts/mod-tuple-layouts/extensions/source/bin/WindRunner/release/WindRunner.dll `
    -CompareLeanClr -StagePlayer
```

Use `-FrozenRunner` with a package-backed runner to record a second WindEngine baseline before comparing the source runner. Desktop CLR and WindEngine share each target framework's guest bytes. The optional LeanCLR run uses the pinned `.NET 10` runtime and the same `net10.0` guest.

The default output directory is `artifacts/mod-tuple-layouts/extensions`. Each framework and backend produces a comparison report and per-selector logs. `-StagePlayer` writes the guest DLLs, callback adapters and x86 desktop output under `player`.
