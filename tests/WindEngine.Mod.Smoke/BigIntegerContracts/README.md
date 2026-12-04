# BigInteger DLL contracts

The same game-mod DLL runs directly on the desktop CLR and through an ordinary Wind callback. The selectors cover scores above 128 bits, signed decimal and hexadecimal checkpoints, a binary save with signed and unsigned byte order, wide and generic checked conversions, constrained integer operators, boxed values and arrays, and UTF-8 short buffers and sliced writes. `ScoreTypeIdentity` checks the defining assembly and its legacy facades, reflection activation, generic integer instance checks, and rejection of a byte view over values containing managed references.

Run with PowerShell 7.4, the .NET 11 SDK, and the Windows x64 and x86 .NET 10.0.15 and .NET 11.0.0 runtimes. The default comparison is strict for the Wind runner. `-Runner` reuses a managed runner, and `-Cases` selects a subset. `-CompareLeanClr` compares both x64 guest images with the pinned Windows x64 LeanCLI and its .NET 10.0.8 BCL. [Pinned oracle preparation](../CoreClrOracle/README.md)

```powershell
$check = './tests/WindEngine.Mod.Smoke/BigIntegerContracts/verify.ps1'
& $check -CompareLeanClr -StagePlayer
& $check -Cases ScoreTypeIdentity -WithLibraries -RequireGameLibraryMatch -CompareLeanClr
& $check -Cases ScoreUtf8,Utf8DefaultDispatch,Utf8DefaultTryParse,Utf8ShortDestinationEffects -WithLibraries -AllowDifferences
& $check -Runner artifacts/mod-wide-numerics-20261204/runner/bin/WindRunner/release/WindRunner.dll `
    -CompareLeanClr -WithLibraries -AllowDifferences -OutputDirectory artifacts/big-integer-contracts/frozen
```

`-WithLibraries` builds a minimal game host against the same backend binary and runs the same adapters through `ModSession` and `ModDispatch`. It compares the default profile with an explicit `WithLibraries` profile for each matching framework assembly version. The default inputs are the original ReadyToRun `System.Runtime.Numerics.dll` from desktop .NET 10.0.15, pinned LeanCLR .NET 10.0.8, and desktop .NET 11.0.0. `-GameLibraries` overrides the image paths. The game passes the library image as bytes and records whether the host CLR has loaded that assembly. The receipt records dependency resolution, reachable IL validation and callback invocation failures separately. Use `-RequireGameLibraryMatch` to include these game comparisons in the strict gate.

`-GameLibraryTimeoutSeconds` optionally extends the supplied-library diagnostic's wall-clock limit for cold runs. The default is one second, and the instruction and memory budgets apply in both configurations.

`ScoreTypeIdentity` matched the desktop CLR on both Windows architectures and both guest targets. Its game replay matched with the default binding and each applicable original library, for ten matches across the four target and architecture combinations.

The guest includes `RuntimeSupport` to replay two dependencies of the original .NET 11 library. A seeded switch is restored on reload and guest updates stay within the session. The exception probe checks the message, inner exception and runtime type of `UnreachableException`.

```powershell
& $dotnet $runner $guest RuntimeSupport Switches default --switch Game.Seeded true --repeat
& $dotnet $runner $guest RuntimeSupport ExceptionType default --repeat
```

`Utf8DefaultDispatch` checks malformed UTF-8 on a slice, the cleared `TryParse` output, the exception from `Parse`, and a valid 129-bit score. `Utf8DefaultTryParse` checks valid input and the resulting value independently. Game logs include interpreted call frames when a supplied-library callback fails.

`ScoreUtf8` checks short-destination status and written count, sliced writes, and a second roundtrip with a larger destination. `Utf8ShortDestinationEffects` is opt-in through `-Cases`. The .NET 10 default UTF-8 formatter writes the prefix that fits even when it returns false and clears the written count. The .NET 11 BigInteger formatter leaves the short buffer untouched in this case.

The frozen `0.1.0-mod.compat.20261204.3` runner matched none of the original 32 default comparisons. Pinned LeanCLR matched five of the original eight selectors for each guest target. It exited with `0xC0000005` during the reflected array read in `ScoreStorage`, stopped with `ArgumentException` at uninitialized-object activation in `ScoreTypeIdentity`, and reported `MissingMethodException` while translating the constrained UTF-8 parse in `ScoreUtf8`.

`-StagePlayer` writes `player/x64/cases.tsv` and `player/x86/cases.tsv` for the default profile. Each `manifest.json` records the guest, adapter and desktop output hashes. Raw managed logs and the separate game comparisons remain under the selected `-OutputDirectory`.
