# Named delegate binding

Run `./tests/WindEngine.Mod.Smoke/DelegateContracts/Names/verify.ps1` in PowerShell 7. It compiles a single `net10.0` guest DLL and compares the desktop and Wind observations for all six named `Delegate.CreateDelegate` overloads. The guest covers inherited and private handlers, virtual slots, overloads, case matching, generic owners, byrefs, enum signatures, boxed receivers and argument validation.

When the pinned LeanCLR executable and CoreLib are available, the script runs the same guest in that CLI. The pinned revision fails the first lookup in the unimplemented `System.Delegate.BindToMethodName` P/Invoke. Logs and input hashes are written under `artifacts/mod-delegate-names`. [Pinned CLI setup](../../CoreClrOracle/README.md)
