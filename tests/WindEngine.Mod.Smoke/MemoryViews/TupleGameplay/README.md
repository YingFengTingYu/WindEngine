# ValueTuple quest rewards

The existing [MemoryRewardGame](../Gameplay/Program.cs) loads the two external `RewardGuest.dll` builds and uses the same packed reward tables as its original cast scenario. The replacement callback loads quest rewards into `(byte Flags, long Quest, byte Reward)[]`. It scans a read-only byte view to queue a quest and uses `Unsafe.Add` on a raw array reference to boost the reward on the next frame. The callback verifies that the cast span refers to the same byte, checks that the typed tuple sees the boost, and writes the flags through the typed view. A later collect frame reads the updated reward. The cast and typed views must agree at the 16-byte x64 stride and the 12-byte x86 stride.

Run the replay from the repository root.

```powershell
./tests/WindEngine.Mod.Smoke/MemoryViews/TupleGameplay/verify.ps1
```

The script uses the packages identified by `artifacts/mod-channels/package.json` and the existing x64 NativeAOT player under `artifacts/mod-memory-views/fixed/native-win-x64/player`. Both controls must pass the original cast workload and report the missing tuple layout on the first game frame with the replacement DLL. The script builds the current game as a managed player. It needs the .NET 10 and .NET 11 runtimes for each checked architecture. It runs x86 too when the x86 .NET host is installed in its standard location or passed as `-X86DotNet`. Use `-BaselineOnly` for the two old-player controls and the CLR runs.

The CLR oracle calls the same staged DLLs on their target framework runtimes. Each guest lifetime runs in a fresh process. The verification script reconstructs cumulative scores from the returned rewards and compares every score and hook state against the game. The game also checks each score-bar pixel on all 19 frames, including the failed replacement, reloads, and unload. The raw logs and SHA-256 receipt are under `artifacts/mod-tuple-layouts/gameplay`.

To verify a candidate package with the staged tuple cases, supply its package manifest and the case lists. Use `-CandidatePackageSource` when its archives are in a separate folder.

```powershell
$caseRoot = 'artifacts/mod-tuple-layouts'
$shared = @(
    "$caseRoot/semantics/final-frozen/player/cases.tsv"
    "$caseRoot/extensions/player/cases.tsv"
    "$caseRoot/callbacks/boxed-final/player/cases.tsv"
)
./tests/WindEngine.Mod.Smoke/MemoryViews/TupleGameplay/verify.ps1 `
    -CandidateManifest "$caseRoot/package.json" `
    -X64Contracts (@("$caseRoot/player-x64/cases.tsv") + $shared) `
    -X86Contracts (@("$caseRoot/player-x86/cases.tsv") + $shared)
```

This builds a managed game against the candidate package, verifies the restored backend hash, and records the results under `artifacts/mod-tuple-layouts/gameplay-candidate`. Each architecture also runs the original cast and memory workloads and the supplied contract manifests.
