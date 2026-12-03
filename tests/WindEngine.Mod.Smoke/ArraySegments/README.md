# Array segment contracts

The guest checks array identity and offsets, slicing, copy and enumeration, covariance, default and empty values, and aliasing through `AsSpan`, `AsMemory`, `Memory<T>`, and `ReadOnlyMemory<T>`. The desktop CLR and the Wind CLR runner pass all five selectors. Pinned LeanCLR passes four. Its `ArgumentException.ParamName` for a short `CopyTo` array is null. Desktop .NET and Wind report `destinationArray`.

```powershell
./tests/WindEngine.Mod.Smoke/ArraySegments/verify.ps1
./tests/WindEngine.Mod.Smoke/ArraySegments/verify.ps1 -CompareLeanClr
```

The script records guest and backend hashes with the per-selector results. Pass `-Guest` or `-WindRunner` to replay a previously built image. The optional LeanCLR check uses the CLI and BCL pinned by the adjacent oracle. [Pinned CLI and BCL setup](../CoreClrOracle/README.md)
