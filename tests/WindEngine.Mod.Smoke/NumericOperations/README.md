# Mixed-width CIL operations

`verify.ps1` assembles one DLL with Windows ILAsm and runs the same methods on Windows x64 CoreCLR 10.0.15 and the managed Wind interpreter. Pass `-X86Dotnet` to include the 32-bit CLR and interpreter. Pass `-CompareLeanClr` after preparing [the pinned Mono interpreter](../Conformance/OfficialCli/compare.ps1) to record its x64 behavior. Logs and DLL hashes go to `artifacts/numeric-operations/verification` by default.

```powershell
$verify = './tests/WindEngine.Mod.Smoke/NumericOperations/verify.ps1'
& $verify -X86Dotnet (Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe') -CompareLeanClr
& $verify -FrozenVersion '0.1.0-mod.modules.g07416fee94d545c3a46649a8b237144c.1'
```

The second invocation requires the frozen predecessor in the local NuGet feed. It checks the predecessor against its recorded behavior and the source interpreter against CoreCLR.

| Selector | Windows x64 CoreCLR and fixed default profile | Frozen x64 default profile |
| --- | --- | --- |
| `MixedComparisons` (`cgt.un`, `clt.un`, `bgt.un.s`, `blt.un`) | `1, 1, 0, 0` | `0, 0, 0, 0` |
| `MixedArithmetic` (`add.ovf.un`, `sub.ovf.un`, `mul.ovf.un`, `div.un`, `rem.un`) | `4294967295, 0, 4294967295, 6148914691236517205, 4294967295` | `18446744073709551615, overflow, 18446744073709551615, 6148914691236517205, 4294967295` |
| `Unordered` (single-precision comparisons and double-precision branches with NaN in either operand) | `6, 6, 1, 1` | `6, 6, 1, 1` |

CoreCLR widens the `int32` operand by sign extension for `cgt.un` and `clt.un`, and by zero extension for the unsigned branches. Its checked `add.ovf.un`, `sub.ovf.un` and `mul.ovf.un` zero-extend the `int32` before operating on the native-width operands. On x86, both stack categories use 32 bits. The x86 selectors return `1, 1, 1, 1`, `4294967295, 0, 4294967295, 1431655765, 1` and `6, 6, 1, 1` respectively. [CoreCLR comparison importer](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/jit/importer.cpp#L7206-L7338) · [CoreCLR arithmetic importer](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/jit/importer.cpp#L6843-L6941)

Pinned LeanCLR refuses the mixed-width comparisons with `ExecutionEngineException`, sign-extends the checked unsigned arithmetic operands and matches the NaN results. Wind's Mono profile retains the tested LeanCLR arithmetic behavior and executes legal mixed-width comparisons with the same results as the default profile. [LeanCLR transformer](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/interp/transformer.cpp)
