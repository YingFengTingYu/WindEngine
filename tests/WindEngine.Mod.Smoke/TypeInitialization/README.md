# Type initialization in the mod interpreter

Run `./tests/WindEngine.Mod.Smoke/TypeInitialization/verify.ps1` in PowerShell 7 after preparing the pinned upstream LeanCLR .NET 10 CLI and CoreLib. The script checks the upstream fixture source hash and builds one managed guest DLL for all three executions. It records the CLI, BCL, source and guest hashes and full observations in `artifacts/coreclr-contracts/type-initialization`. [Reference CLI setup](../CoreClrOracle/README.md) · [Recorded results](observations.json)

The upstream `FailedInitializer` and `RecursiveInitializer` originate in revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c`. All three runtimes wrap the failing initializer, preserve its inner exception and return the same wrapper on the second and third access. The recursive initializer reads its zero-initialized field before assigning one. The additional guest cases call `RuntimeHelpers.RunClassConstructor`, verify the original guest exception type, exercise two closed generic types independently and test nested exception wrapping with an outer filter and an inner finally.

On Windows x64 the Wind VM and desktop CLR emitted 12 identical observations. Upstream LeanCLR/CoreLib 10.0.8 emitted empty `TypeInitializationException.TypeName` values for the three queried types. The other nine observations matched. [Expected desktop and Wind output](expected.txt)
