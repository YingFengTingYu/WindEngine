# Interface map contracts

Run from the repository root.

```powershell
dotnet run --project tests/WindEngine.Mod.Smoke/DelegateContracts/InterfaceMap/InterfaceMap.csproj -c Release
```

The runner sends the same compiled fixture image through CoreCLR and the package interpreter. It compares interface and target method order, reflection metadata, invocation, errors, and the four mutable `InterfaceMapping` fields. For abstract classes with unresolved slots, the runner removes declarations that C# requires but the CLR loader permits a fixture to omit.

The VM also maps framework interface declarations from the embedded .NET 10 catalog. The runner exercises dictionaries, generic math, inherited method slots, open types, rectangular arrays and array covariance. The CLR rejects a generic interface map on a vector even when the vector implements the interface. The companion fixture invokes the selected methods and compares the same DLL with desktop CLR and the pinned LeanCLR runner. [Framework method invocation tests](../FrameworkMap/README.md)
