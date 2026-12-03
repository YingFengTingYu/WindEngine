# Linked-module gameplay

Run `pwsh -File tests/WindEngine.Mod.Smoke/LinkedModGameplay/verify.ps1` from the repository root with the .NET 11 SDK and the .NET 10 and 11 reference packs and runtimes installed. The script builds a managed game host and uses the SDK's Roslyn compiler to produce a manifest assembly and a real linked module for each target. Each target runs once with a `.netmodule` child and again with a metadata-bearing `.dll` child.

Pass `-X86Dotnet 'C:/Program Files (x86)/dotnet/dotnet.exe'` on Windows to also run both guest targets in the x86 .NET 10 host.

The game supplies the guest images, private dependency, and linked content as `ModPackage` files under `mods/score/`. `ModSession` runs the entry method and discovers callbacks in both code modules. The assertions cover direct calls and fields across module boundaries, closed generic statics, independent module initializers, scoped token resolution, assembly and module reflection, and linked content. For manifests with linked code and raw resource files, the fixture checks the .NET Framework 4.8 resource-module lookup, filtering, and loaded-module behavior. The missing-module and mismatched-hash cases verify that the previous mod stays active after a failed reload. A successful reload restores fresh module and generic state.
