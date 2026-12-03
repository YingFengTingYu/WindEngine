# Multicast delegate contract

Run the fixture from the repository root with PowerShell 7 and the .NET 10 runtime.

```powershell
./tests/WindEngine.Mod.Smoke/DelegateContracts/Multicast/verify.ps1
```

The script builds one guest DLL and runs its 15 cases individually on CoreCLR and in a WindEngine mod session. It compares the ordered output and records per-case logs, exit codes, and guest and backend SHA-256 hashes under `artifacts/mod-delegate-multicast`.

The cases cover both `Delegate.Combine` collection overloads, invocation-list identity, rightmost and repeated removal, delegate equality and hash-based collections, cloning, and enumerator state and copy semantics. The reflection cases distinguish a closed virtual method from a same-name overload and the scoreboard case uses normal C# event subscription and removal.

To add an upstream LeanCLR comparison, pass `-LeanCli` and `-LeanBclDirectory` with the prepared CLI and CoreLib directory. The observed LeanCLR build used CoreLib 10.0.8 and matched nine CoreCLR cases. The six other cases reported missing native support for `Delegate.InternalEqualMethodHandles`. The script records the upstream results in the same report. [CLI and BCL preparation](../../CoreClrOracle/README.md)
