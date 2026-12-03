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

Add `-CompareLeanClr` after preparing the two reference executables with [Conformance/OfficialCli/compare.ps1](../Conformance/OfficialCli/compare.ps1) and [CoreClrContracts/legacy-matrix.ps1](../CoreClrContracts/legacy-matrix.ps1). The pinned Mono build runs byte-identical copies of the Framework images with `.dll` filenames. The pinned CoreCLR build runs a fixture compiled against the .NET 10 reference pack. Its Framework-image load path requires additional `mscorlib` facade dependencies. Both pinned loaders return an unimplemented error for cross-module type references and `File`-backed type exports. [Mono loader source](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/metadata/module_def.cpp#L828-L948) · [CoreCLR loader source](https://github.com/focus-creative-games/leanclr/blob/9a8ce810b75da72cc0c0e55c2c21480f9287c64c/src/runtime/metadata/module_def.cpp#L839-L959)
