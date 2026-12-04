# Linked CLI modules

Run the oracle from the repository root on Windows with PowerShell 7, the .NET Framework 4.8 targeting pack, and desktop .NET 10 and .NET 11.

~~~powershell
pwsh -NoProfile -File tests/WindEngine.Mod.Smoke/LinkedModules/verify.ps1
~~~

Roslyn emits a real netmodule with `/target:module`, attaches it to the manifest with `/addmodule`, and builds a separate consumer with `/reference`. The script checks the manifest's metadata-bearing `File` row and SHA-1, the public `ExportedType` pointing to that row, and the different `TypeRef` scopes of the two object calls. All three desktop hosts run the same Framework-targeted images. Logs and image hashes are written to `artifacts/mod-linked-modules/oracle`.

| Observation | .NET Framework CLR v4 | Desktop .NET 10 and .NET 11 | Pinned LeanCLR builds |
| --- | --- | --- | --- |
| Manifest-only method and type lookup | 42 and `Fixture.Manifest` | Same | Same |
| `Assembly.GetType` for the linked type | `Fixture.LinkedWidget` | `FileLoadException` | Process exit `0xC0000409` |
| Construction and instance call from the manifest and a separate consumer | Both return 42 | Both throw `FileLoadException` | Both exit `0xC0000409` |
| `Assembly.GetModules` | Two modules | `FileLoadException` | One module |
| `Assembly.GetTypes` | Contains both fixture types | `FileLoadException` | Contains the manifest fixture type |

The desktop .NET failures have HResult `0x8013101E`. The recorded Windows x64 comparison used Framework release 533509, .NET 10.0.15, and .NET 11.0.0.

Run `verify-module-names.ps1` on Windows x64 to compare renamed manifests and stream loads. It compiles `Rules.dll` with scope `Rules.Scope`, copies it to `PackedRules.dll`, and checks the interpreter against CLR 4 for both single-file and linked assemblies. Desktop .NET 10 and 11 also run the single-file and stream cases. The disk module reports `PackedRules.dll` as its name, the streamed module reports `<Unknown>`, and both use `Rules.Scope` for `ScopeName`, `ToString()`, and case-insensitive lookup. Pass `-WindRunner <path-to-WindRunner.dll>` to reuse a managed build.

The same probe calls `Module.FindTypes` on the manifest and child. It compares the visited types, callback order, criteria identity, runtime array type, and the effects of a filter throwing. It also exercises direct, dynamic, and reflected delegate calls. A guest subclass that overrides `GetTypes` exposes changes made to the supplied array. Run `../AssemblyTypes/verify-partial-load.ps1` to check that a missing dependency or invalid field layout raises `ReflectionTypeLoadException` before the first filter call. LeanCLR's pinned Mono library contains an IL implementation of `FindTypes` that calls virtual `GetTypes` and `TypeFilter.Invoke`. [Upstream library](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/libraries/mono-4.5/mscorlib.dll)

The script also writes `cases.tsv` with both disk fixtures, their hook adapters, and the CLR 4 transcripts. Pass this file to the Windows player verifier with `-AdditionalCases` to exercise discovery in a game built from the packaged SDK.

Pass `-CheckAssemblyActivation` to `verify-module-names.ps1` to instantiate `Fixture.LinkedWidget` by name through the renamed manifest assembly. Both CLR 4 and Wind resolve the case-insensitive name to `LinkedWidget.netmodule`, pass 41 to its constructor, and return 42 when its instance method is called.

Add `-CompareLeanClr` after preparing the two reference executables with [Conformance/OfficialCli/compare.ps1](../Conformance/OfficialCli/compare.ps1) and [CoreClrContracts/legacy-matrix.ps1](../CoreClrContracts/legacy-matrix.ps1). The pinned Mono build runs byte-identical copies of the Framework images with `.dll` filenames. The pinned CoreCLR build runs a fixture compiled against the .NET 10 reference pack. Its Framework-image load path requires additional `mscorlib` facade dependencies. Both pinned loaders return an unimplemented error for cross-module type references and `File`-backed type exports. [Mono loader source](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/metadata/module_def.cpp#L828-L948) · [CoreCLR loader source](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/runtime/metadata/module_def.cpp#L839-L959)
