# Framework generic type construction

Run `pwsh -File tests/WindEngine.Mod.Smoke/FrameworkGenericReflection/verify.ps1` with the .NET 10 targeting pack, .NET 10 and .NET 11 desktop runtimes, and the repository's build SDK. The script compiles one guest image and runs it on both desktop runtimes and the managed Wind VM. It covers closed and open framework generic types, constraints and invalid arguments, and calls through the existing list, dictionary, tuple, and nullable bindings.

Pass `-OracleOnly` to collect desktop observations without running Wind. Pass `-CompareLeanClr` to also run the pinned Mono and CoreCLR executables prepared by the existing [LeanCLR comparison scripts](../LinkedModules/README.md). The Mono fixture targets its own mscorlib. The CoreCLR fixture uses the same image as the desktop comparison.

| Fixture case | .NET 10, .NET 11, Wind | Pinned LeanCLR Mono | Pinned LeanCLR CoreCLR |
| --- | --- | --- | --- |
| Closed type identity | Pass | Pass | Pass |
| Open generic parameters | Pass | A definition constructed from its own parameters has different identity | Same |
| Constraints | Pass | Accepts `Nullable<string>` and `Nullable<int?>` | Same |
| Collection construction and invocation | Pass | Pass | Pass |
| Tuple and nullable construction and invocation | Pass | Reflected `Nullable<int>.GetValueOrDefault` differs from the compiled call | Pass |

The LeanCLR open-type and constraint cases end at their first differing assertion. The script writes each process's output and exit code to `artifacts/framework-generic-reflection`.
