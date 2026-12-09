# Mono metadata and number formatting

Run the independent managed probe from the repository root.

```powershell
dotnet run --project tests/WindEngine.Mod.Smoke/MonoContracts/Runner -c Release
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite CorlibTests -Filter HasInstantiation_ -OutputDirectory artifacts/mono-handle-tests
```

The runner also executes the same guest DLL under Turkish formatting and French UI culture, switches to a backend configured with `WithInvariantGlobalization()`, and checks the original cultures again. The invariant profile uses invariant text and numbers, applies ordinal string comparisons, and rejects named cultures. It takes precedence over Mono culture data when both options are enabled. The following command runs the same assertions directly on an invariant .NET runtime.

```powershell
$env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = '1'
dotnet run --project tests/WindEngine.Mod.Smoke/MonoContracts/Runner -c Release -- --invariant-clr
Remove-Item Env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT
```

The probe runs identical guest method bodies against the modern and `mscorlib` assembly identities. For a guest referencing `mscorlib`, the VM models the Mono metadata for `System.RuntimeType` and the nonpublic static `RuntimeTypeHandle.HasInstantiation(System.RuntimeType)`. It checks the method visibility, argument count and types, and reads generic shape from the guest metadata. An open or constructed generic type has an instantiation. Generic parameters, arrays, pointers and byrefs return false.

The upstream test runs 15 original methods. The desktop CLR lacks the tested Mono signature, so a row can have `Status = reference-failed` and `Vm = null` when the VM passed every assertion. The official LeanCLR comparison records the reference and VM outcomes independently. [Upstream assertions](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed/CorlibTests/InternalCall/TC_System_RuntimeTypeHandle.cs)

`WithMonoCompatibility()` applies the pinned LeanCLR number formats for `en`, `en-US`, `zh` and `zh-CN` to cultures returned by the backend. The VM applies the numeric data to a culture clone so composite formatting and its `NumberFormat` property agree. Other locales use the host's globalization data. [LeanCLR number format tables](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/icalls/system_globalization_culturedata.cpp)

The same four number formats support players built with invariant globalization and predefined cultures only. The VM supplies the named identities when the host rejects their construction.

## Published players

`-IncludeMonoContracts` adds 35 external assertions to the Windows or browser smoke test. The selection includes the 24 original methods that distinguish the fixed LeanCLR release from the desktop CLR, plus 11 methods from the separate GC assembly. All 35 cases use the same adapters, original test DLLs and session setup on both players. The browser runner verifies HTTP requests for every DLL and the adapter manifest.

```powershell
./samples/Hello/examples/Hello.Mod/verify.ps1 -FreshPackages -IncludeMonoContracts
./tests/WindEngine.Mod.Smoke/Web/verify.ps1 -Version <version-printed-by-the-first-command> -IncludeMonoContracts
```

To stage and execute the same inputs on the managed desktop host:

```powershell
./tests/WindEngine.Mod.Smoke/Conformance/stage-mono-contracts.ps1 -Destination artifacts/mono-contract-dry-run -VerifyManaged
```
