# Activation with constructor arguments

`verify.ps1` runs identical .NET 10 and .NET 11 guests on the desktop CLR and Wind's managed interpreter. The selectors exercise `Activator.CreateInstance(Type, object?[]?)` through public overload selection, `params` expansion, `ref` argument copy-back, value types, closed generics, constructor exceptions and invalid targets. They also construct `LinkedList<T>`, `LinkedListNode<T>` and other bound collections through framework metadata.

`AssemblyConstructors` exercises the three overloads of `Assembly.CreateInstance` with a type name. It compares case sensitivity, private constructors, argument copy-back, exceptions, and the lookup order when a missing name and nonempty activation attributes are supplied together. `AssemblyOverrides` uses guest subclasses to observe the virtual calls to `CreateInstance` and `GetType`. Run `verify.ps1` without arguments for the ordinary managed comparison.

In LeanCLR's pinned CoreCLR library (`9a8ce810`), both short overloads call the seven-argument virtual overload. The Windows .NET 10 and 11 comparisons exercise this dispatch. The pinned Mono library (`71e023be`) declares both short overloads virtual and its two-argument body calls `GetType` and `Activator.CreateInstance(Type)` directly. Matching Mono-specific subclasses that override these slots remains a separate compatibility item. [Pinned libraries used for comparison](../LinkedModules/README.md)

```powershell
$verify = './tests/WindEngine.Mod.Smoke/ActivatorArguments/verify.ps1'
& $verify -X86Dotnet (Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe') -StagePlayer `
    -FrozenVersion '0.1.0-mod.modules.g07416fee94d545c3a46649a8b237144c.1'
```

Use the .NET 11 SDK with the .NET 10.0.15 and .NET 11 runtimes. `-FrozenVersion` checks the preceding package from the local NuGet feed. `-StagePlayer` emits the guest images, adapters, desktop observations and `player/cases.tsv`. A separate fixture passes the same signatures through the game's explicit `WithLibraries` configuration, using the original ReadyToRun `System.Collections.dll` as the source of executable CIL. [Framework IL comparison](../FrameworkIlLibraries/verify.ps1) · [CoreCLR activation flags](https://github.com/dotnet/runtime/blob/v10.0.15/src/libraries/System.Private.CoreLib/src/System/Activator.cs#L15-L27)
