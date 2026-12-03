# Channels differential replay

The same C# sources build runnable `net10.0` and `net11.0` guest DLLs. Each selector runs in its own process on desktop .NET and in a separate default-profile WindEngine mod session through `WindRunner`. The `net10.0` DLL also runs directly in the pinned upstream LeanCLR process.

## Contract coverage

| Selectors | Behavior checked |
| --- | --- |
| `BoundedBurst`, `ReadPublishedFrames`, `CancelPendingRead` | The original NKG-shaped burst, configured async drain, and cancellation of a suspended iterator |
| `Options`, `InvalidOptions`, `Rendezvous` | Defaults and mutable options, option snapshots, invalid arguments, and zero-capacity handoff |
| `EndpointsAndValues`, `DropModes`, `DropCallback` | Endpoint and task identity, implicit conversions, null and guest struct items, peek and count, all three drop modes and the exact dropped objects |
| `WaitAndHandoff`, `Completion`, `FaultedCompletion` | Pending reads and writes, wait results, graceful drain, closure, and original producer exception identity |
| `PendingCancellation`, `PreCanceledOperations` | Cancellation token identity and queue state after pending or pre-canceled read and write operations |
| `ResumedIteration`, `EarlyIterationExit`, `FaultedIteration` | Actual suspension and resumption, configured and unconfigured iteration, disposal after early return and a body fault, and producer fault propagation |

## Baselines

Desktop .NET 10.0.15 and 11.0.0 match all 34 selector observations in [expected.json](expected.json). The original LeanCLR CLI at revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` matches 15 selectors. `CancelPendingRead` and `PendingCancellation` each exit independently with `0xC0000409` and empty stdout and stderr. The frozen WindEngine package `0.1.0-mod.views.g959a41c4e1e94254b501005d54272f97.1` reports an unavailable Channels framework call in all 34 cases. [Pinned inputs and negative observations](baseline.json)

## Run

Prepare the upstream CLI and BCL using the existing CoreCLR fixture setup. The replay checks the CLI, CoreLib, and Channels DLL hashes, the frozen NuGet package hash, and the frozen backend image loaded by its runner. [CoreCLR fixture setup](../CoreClrContracts/README.md)

```powershell
./tests/WindEngine.Mod.Smoke/Channels/verify.ps1
```

Use `-BaselineOnly` to run the desktop, LeanCLR, and frozen WindEngine controls by themselves. Use `-FixtureRoot` when the upstream files are outside `artifacts/coreclr-contracts`. The default receipt at `artifacts/mod-channels/contracts/results.json` records every process result, the guest and backend hashes, and the paths to raw stdout and stderr. The script reports mismatches after collecting the independent observations.

The game-player runner uses the same guest images and selector list. Use the following command to stage the DLLs, adapters, and desktop output files consumed by the game's `--replay-cases` option.

```powershell
$contracts = 'artifacts/mod-channels/contracts'
./tests/WindEngine.Mod.Smoke/Channels/stage-player.ps1 `
    -Runner "$contracts/source-sdk/bin/WindRunner/release/WindRunner.dll" `
    -GuestSdk "$contracts/sdk" `
    -OutputDirectory "$contracts/player"
```
