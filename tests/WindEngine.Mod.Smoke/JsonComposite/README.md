# JSON serialization smoke test

From the repository root, run the CLR and Wind comparisons with PowerShell 7.4 and the .NET 10 runtime installed.

```powershell
pwsh -File tests/WindEngine.Mod.Smoke/JsonComposite/verify.ps1
```

The script builds the guest once and compares both runtimes using the same assembly. The five cases exercise nested records and collections, declared types and `object` polymorphism, interface and struct properties, JSON annotations, getter failures, cycles, and the default depth limit.

Pass `-Runner` with the path to an existing `WindRunner.dll` to reuse it. To replay the same compiled guest in a smoke test game player, run the player with `--replay-cases artifacts/mod-json-composite/player/cases.tsv`.
