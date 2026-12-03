# Module handle replay

Run `verify.ps1` in PowerShell with the .NET 10 runtime installed. The script builds one guest and its dependency, then runs each case on CoreCLR and on the managed Wind runner. It saves the loaded image hashes and case logs in `artifacts/mod-module-handles` by default.

The fixture checks the metadata-token aliases, closed generic `TypeSpec` and `MethodSpec` resolution, field `MemberRef` resolution, handle identity, and error types. Two package modules deliberately use the same token numbers for different definitions. Framework cases use original definition tokens from the runtime catalog and check that a resolved filesystem method still requires the package filesystem profile for execution.
