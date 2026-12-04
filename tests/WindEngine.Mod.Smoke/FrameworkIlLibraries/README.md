# Executing a game-supplied framework library

Run `pwsh -File tests/WindEngine.Mod.Smoke/FrameworkIlLibraries/verify.ps1` on Windows x64 with desktop .NET 10.0.15. The script uses the restored `Microsoft.NETCore.App.Runtime.win-x64/10.0.15` package. Pass `-RuntimePackDirectory` to select another directory containing those runtime files.

The fixture checks that the desktop CLR and the game's `WithLibraries` profile receive the same unmodified `System.Collections.dll`. It compares compiled and reflected calls to `LinkedList<T>` and `SortedList<TKey,TValue>`, including reflected activation and method-body access. The ReadyToRun image supplies CLI IL to the interpreter. The fixture verifies the loader rejects the same image in a mod package and keeps `System.Private.CoreLib` reserved even for game libraries. It also checks that the framework catalog supplies metadata without a method body.

The managed build and comparison log are written to `artifacts/framework-il-libraries`.

Pass `-StagePlayer` to generate `player/cases.tsv`, a guest, an adapter, and the desktop observation. Pass that same TSV to both Windows players' `--replay-cases` entry point or to the browser [bundle stager](../Web/LinkedGameplay/README.md) as an additional case. The `framework-il` replay profile reads `game-libraries/System.Collections.dll` beside the TSV and checks its pinned SHA-256 before granting it through `WithLibraries`. The replay also verifies loader rejection when the same image is supplied as an ordinary mod file. The browser manifest lists the library separately from the mod's files, and both replay receipts record the library hash.

A cold managed replay of the browser endpoint reached the default one-second limit at the first 256-instruction check. The portable profile allows ten seconds for the first interpreted call and keeps the default instruction limit.
