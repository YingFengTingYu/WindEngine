# Array pool contracts

This fixture compares the shared array pool with the desktop CLR. It exercises closed generic identity, zero and small rentals, reference and guest value types, buffer clearing, invalid arguments, and rentals close to the VM allocation limit. The same-process host checks that returned data can be reused within a VM and that simultaneous sessions and reloads get fresh pools. The budget case runs only in Wind so the desktop CLR never attempts the oversized allocation.

```powershell
$x86 = 'C:/Program Files (x86)/dotnet/dotnet.exe'
& ./tests/WindEngine.Mod.Smoke/ArrayPoolContracts/verify.ps1 -X86Dotnet $x86
```

Use `-Runner` to reuse an existing interpreter build. `-CompareLeanClr` also compares the .NET 10 x64 guest to the pinned LeanCLR CLI. Add the official runtime DLL to the BigInteger game replay to exercise the pool from the library's interpreted IL.

```powershell
& ./tests/WindEngine.Mod.Smoke/BigIntegerContracts/verify.ps1 -Cases ScoreRange -WithLibraries -X86Dotnet $x86
```

Wind retains at most one returned buffer per size bucket and caps the cache across the VM. The documented API allows a pool to release a returned buffer. [ArrayPool<T>.Return](https://learn.microsoft.com/en-us/dotnet/api/system.buffers.arraypool-1.return?view=net-10.0)
