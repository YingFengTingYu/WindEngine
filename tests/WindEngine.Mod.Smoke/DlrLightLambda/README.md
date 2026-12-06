# DLR light lambda scoring

The guest calls `Utils.LightLambda<T>.Compile(int.MaxValue)` from the original Dynamic Language Runtime 1.3.5 package. The expression has local variables, a loop, branches, and an inner lambda that updates a captured score. The inputs exercise the loop and combo branches, including zero rounds and a repeated scoring call. Desktop .NET 8 and WindEngine both print `78`, `21`, `0`, and `78`. The fixture also compares `StrongBox<T>.Value` and `IStrongBox` behavior directly.

The expression uses addition and plain assignments for arithmetic in the loop because the DLR 1.3.5 light compiler rejects compound assignments and some arithmetic expression nodes. The fixture is independent of IronPython's compilation and execution of Python source code.

Use the .NET 8 `dotnet.exe` and `System.Linq.Expressions.dll` from the same runtime. The WindEngine runner uses the unmodified library through `WithLibraries` and records the file hashes with the results.

```powershell
./tests/WindEngine.Mod.Smoke/DlrLightLambda/verify.ps1 `
    -ClrHost C:/net8/dotnet.exe `
    -ExpressionLibrary C:/net8/shared/Microsoft.NETCore.App/8.0.34/System.Linq.Expressions.dll
```
