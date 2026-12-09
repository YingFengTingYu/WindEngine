# Delegate rewards in CoinGame

Run the managed replay from the repository root with PowerShell 7, a .NET 11 SDK, a .NET 10 runtime, and the local Mod packages required by the sample. Use `-WindEngineVersion` if the sample packages were built with a different version. [Sample setup](../../../../samples/Hello/examples/Hello.Mod.Game/README.md)

```powershell
./tests/WindEngine.Mod.Smoke/DelegateContracts/Gameplay/verify.ps1
```

The script uses the regular `Hello.Mod.Game` executable with the source-built .NET backend. It runs the original game once, then stages two copies of the player to try both replacement orders between the external `net10.0` and `net11.0` award DLLs. Both use the same private MathNet dependency as the original mod.

Use `-UsePackagedBackend -WindEngineVersion $modVersion` to run this managed replay with the backend from newly built local packages.

The new award rule adds a named medal handler and the explicit season handler found through `Type.GetInterfaceMap`. It removes a duplicate subscription, checks the surviving delegate references, and invokes the event with a by-reference score argument through `DynamicInvoke`.

Both replacement orders must reproduce all 11 original frame observations, including the framebuffer award bar and the final total of 181. Each guest logs the first 34-point award before replacement or the 36- and 21-point awards afterward. This checks which DLL supplied the result while Lua and JavaScript keep their own lifecycles. The script writes the report, staged player and guest files, and per-run logs under `artifacts/coin-game-delegates`.

## Replay a packaged Windows NativeAOT player

Add `-UseRewardPool` when building the guests to compute the medal from two sliced arrays of rewards. The mod merges the two pools, removes retired rewards and sums the surviving 2-point and 1-point medals. Both target frameworks must produce the original 11 frames in both replacement orders. The resulting `guests` directory can be reused on another player.

Add `-UseAwardBinder` to compile an overloaded medal rule. The mod supplies its own reflection binder, checks that the game offered both overloads and forwards selection to `Type.DefaultBinder`. It then binds the selected method as a delegate that updates the score by reference. Both switches may be used together.

Publish with `IncludeDelegateReplay` and the version of the Mod packages in `artifacts/packages`. Pass the same `-GuestDirectory` to both architecture runs to use identical guest DLLs. The first replay exports them under its `guests` directory. Prepare the optional desktop CLR comparison with the same Mod package version. [FrameworkMap verifier](../FrameworkMap/verify.ps1)

```powershell
$rid = 'win-x64'
$player = "artifacts/coin-game-delegates/player-$rid"
./tests/WindEngine.Mod.Smoke/DelegateContracts/FrameworkMap/verify.ps1 -ModPackageVersion $modVersion
dotnet publish samples/Hello/examples/Hello.Mod.Game -c Release -r $rid -p:PublishAot=true `
    -p:IncludeDelegateReplay=true "-p:WindEngineVersion=$modVersion" -o $player
./tests/WindEngine.Mod.Smoke/DelegateContracts/Gameplay/verify.ps1 `
    -Player "$player/Hello.Mod.Game.exe" -Architecture x64 -WindEngineVersion $modVersion `
    -FrameworkMapDirectory artifacts/mod-framework-map/replay
```

The verifier checks the executable's PE machine and absence of a CLR header, then records the Mod package version, package SHA-256, and exact replay file hashes. The same published executable runs the baseline, both replacement orders, and the staged framework interface map guest. Framework map output must match the desktop CLR reference line for line.
