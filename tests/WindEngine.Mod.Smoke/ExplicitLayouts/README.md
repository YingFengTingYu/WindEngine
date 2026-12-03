# Explicit layout validation

This probe assembles the original `InvalidLayouts.il` from LeanCLR revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` and resolves individual types in the resulting mixed-validity assembly. Wind reads field metadata and computes reference and scalar byte ranges. Range checks cover nested value fields and checked field extents without allocating a buffer proportional to the field offset.

On Windows x64, desktop .NET 10.0.15, the pinned LeanCLR CLI with CoreLib 10.0.8 and Wind agreed on 13 observations. All three raised `TypeLoadException` twice for each upstream invalid reference layout. They also rejected a value type embedding an invalid layout, loaded a nested reference slot with a compatible alias, loaded a scalar union and returned the same object from both direct reference aliases. [Recorded observations](observations.json)

The upstream native harness additionally requests field initialization twice for `BadOffsetOverflow` and requires a type-load error. Wind returns `TypeLoadException` on both requests. During the initial desktop check the process printed `Out of memory.` while resolving this upstream type. The replay runs this one case only in the Wind metadata validator.

Prepare the pinned CLI and .NET 10.0.8 BCL as described by CoreClrOracle, then run the script below using PowerShell 7. It uses the .NET Framework IL assembler and the installed WindowsDesktop .NET 10.0.15 assemblies for legacy `mscorlib` type forwarders. The three hosts receive the same fixture image in each run. The assembler can assign a fresh module ID between runs. [CLI preparation](../CoreClrOracle/README.md)

```powershell
./tests/WindEngine.Mod.Smoke/ExplicitLayouts/verify.ps1
```
