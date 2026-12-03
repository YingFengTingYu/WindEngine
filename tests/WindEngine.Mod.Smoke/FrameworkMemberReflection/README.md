# Framework member reflection

`verify.ps1` builds a guest fixture and the source Wind runner, then compares the same guest bytes on pinned Windows .NET 10.0.15 CoreCLR and the managed mod VM. The fixture checks original metadata tokens, binding flags, generic and inherited members, property values, literal fields and the mapped `AppDomain.AssemblyLoad` event. The denied cases reach an unbound property accessor, event accessor, instance field and static field.

Run `pwsh -File tests/WindEngine.Mod.Smoke/FrameworkMemberReflection/verify.ps1` from the repository root. Pass `-FrozenRunner` with the path to a pre-change `WindRunner.dll` to reproduce the earlier gaps using the same fixture.
