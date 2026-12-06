# Microsoft expression libraries in WindEngine mods

The guest targets `net8.0` and `net10.0`. Each run executes the same guest DLL on the desktop CLR and in a WindEngine mod package. Supply the matching unmodified `System.Linq.Expressions.dll` as a mod package dependency or through the game's `WithLibraries` profile. WindEngine interprets the library's managed IL. The runtime pack and guest assembly references must have matching versions. The comparison records guest, library and interpreter SHA-256 digests. [Dynamic binder implementation](https://github.com/dotnet/runtime/blob/v10.0.15/src/libraries/System.Linq.Expressions/src/System/Dynamic/DynamicMetaObjectBinder.cs) · [Call-site implementation](https://github.com/dotnet/runtime/blob/v10.0.15/src/libraries/System.Linq.Expressions/src/System/Runtime/CompilerServices/CallSite.cs)

| Case | Observation |
| --- | --- |
| `VisitClosedLambda` | Reflect a guest property, create its expression, and replace a constant using a guest visitor while preserving parameter identity |
| `NamedLookup` | Resolve a named guest method, close its generic arguments, verify the requested signature and execute the created delegate |
| `DlrBind` | Run `DynamicMetaObjectBinder.Bind` with a guest override. Observe the type restriction, return label and reward value |
| `CallSiteFactory` | Construct the original `CallSite<T>` from a delegate type. Verify binder identity, then call the target twice through the original update and cache paths |
| `CallSiteExpressionRules` | Return `null` from `BindDelegate`, execute guarded rules from `Bind`, and compare rebinds and cache hits for two `CallSite<T>` signatures |
| `ReentrantCallSiteExpressionRules` | Enter the same site while binding its first rule, then reuse both resulting rules |
| `RequiredCallSiteExpressionLibrary` | Compare two rule invocations with the supplied library and verify the missing-library diagnostic when the library is omitted |
| `ExpandoDictionary` | Add, read and remove members through the dictionary interface |
| `ExpandoDynamicMembers` | Reuse member sites across instances, change their shapes, distinguish null from missing, and invoke a delegate member |
| `GuestDynamicObjectMembers` | Use real member binders with a guest `DynamicObject` subclass and observe CLR-property, delegate and missing-member fallbacks |
| `GuestDynamicObjectIndexAndConvert` | Use index and conversion binders across two instances, including unsupported index and conversion requests |
| `CompileClosedLambda` | Ask the original expression library for interpreted execution and invoke the resulting delegate twice |

Build the fixture and regular managed runner from the repository root. Use a Windows x64 runtime pack matching the guest and desktop host.

```powershell
$build = 'artifacts/expression-libraries/sdk'
dotnet build ./tests/WindEngine.Mod.Smoke/ExpressionLibraries/ExpressionProbe.csproj --artifacts-path $build -c Release
dotnet build ./tests/WindEngine.Mod.Smoke/CoreClrOracle/WindRunner.csproj --artifacts-path $build -c Release
$cases = 'VisitClosedLambda','NamedLookup','DlrBind','CallSiteFactory','CompileClosedLambda'
$library = "$env:USERPROFILE/.nuget/packages/microsoft.netcore.app.runtime.win-x64/10.0.15/runtimes/win-x64/lib/net10.0/System.Linq.Expressions.dll"
./tests/WindEngine.Mod.Smoke/CoreClrOracle/compare-guest.ps1 -Guest "$build/bin/ExpressionProbe/release_net10.0/ExpressionProbe.dll" `
    -GuestType ExpressionProbe -Runner "$build/bin/WindRunner/release/WindRunner.dll" `
    -OutputDirectory artifacts/expression-libraries/net10 -Cases $cases -Libraries $library -WindProfile extended
```

For the .NET 8 run, use `release_net8.0`, the `System.Linq.Expressions.dll` from the 8.0.34 runtime pack, and the x64 .NET 8 `dotnet.exe` as `-ClrHost`. Use the .NET 10-or-later `dotnet.exe` as `-WindHost` to run the same managed interpreter.

Run `verify-callsite-rules.ps1 -ExpressionLibrary $library` in this directory to compare the three expression rule cases. The script repeats the desktop run with dynamic code disabled and checks both hosts' `RuntimeFeature.IsDynamicCodeSupported` value. Use `-Runner` to reuse a managed runner. For .NET 8, pass `-GuestTargetFramework net8.0` and `-ClrHost` with the matching desktop host.

Add `-DynamicModels` to compare the four `ExpandoObject` and `DynamicObject` cases. The dynamic cases use guest binder subclasses with the supplied expression library.

### Mod package dependencies

The package loader accepts the original Windows x64 `System.Linq.Expressions.dll` and `Microsoft.CSharp.dll` from .NET 8.0.34 or .NET 10.0.15 as dependencies of the mod's entry assembly. It checks each assembly's identity and file SHA-256. A package and game can share a byte-identical copy of each library. The loader rejects duplicate copies inside one mod package, modified copies and a same-name package copy conflicting with the game's library.

```powershell
./tests/WindEngine.Mod.Smoke/ExpressionLibraries/verify-callsite-rules.ps1 `
    -ExpressionLibrary $library -PackageExpressionLibrary `
    -OutputDirectory artifacts/expression-libraries/bundled-rules
./tests/WindEngine.Mod.Smoke/ExpressionLibraries/verify-callsite-rules.ps1 `
    -ExpressionLibrary $library -PackageExpressionLibrary -DynamicModels `
    -OutputDirectory artifacts/expression-libraries/bundled-models
```

Without the library, a guest binder can supply a delegate through `BindDelegate`. Returning `null` requests an expression rule and raises `NotSupportedException` with instructions for supplying the library.

## C# dynamic binding

`verify-csharp-dynamic.ps1` compares calls emitted by the C# compiler. The cases read and write a public field and a property at the same call sites, invoke methods after a rebind, and verify that the binder rejects access to a private property. `-PackageLibraries` puts both libraries in the mod package. The script uses the game's library profile by default. Use `-Runner` to reuse an existing managed runner.

```powershell
./tests/WindEngine.Mod.Smoke/ExpressionLibraries/verify-csharp-dynamic.ps1 `
    -ExpressionLibrary 'C:/net10/shared/Microsoft.NETCore.App/10.0.15/System.Linq.Expressions.dll' `
    -CSharpLibrary 'C:/net10/shared/Microsoft.NETCore.App/10.0.15/Microsoft.CSharp.dll' `
    -PackageLibraries
```
