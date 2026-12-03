# Runtime async contracts

Run the managed check with the .NET 11 SDK and both the .NET 10 and .NET 11 runtimes installed.

```powershell
pwsh -File tests/WindEngine.Mod.Smoke/TargetFrameworks/RuntimeAsync/Contracts/verify.ps1
```

The script builds a .NET 11 guest with `runtime-async=on`, runs its assertions on desktop CLR 11, and stages the guest DLL, its SHA-256, and the observations in `artifacts/mod-target-frameworks/runtime-async-contracts/replay`. The .NET 10 interpreter runner checks the target framework, runtime async method flags, and emitted `AsyncHelpers` signatures before replaying the identical DLL.

The guest uses separate begin, complete, and observe hooks. Pending completion sources and manual awaiter callbacks control when work can resume. The observations cover nested `Task` and `ValueTask` methods, a generic value type local across suspension, `Task.Yield`, filters and cleanup, fault and token identity, a shared pending source, synchronous completion, and custom awaiter callback identity.

Desktop CLR 11 also completes 300 recursive calls before the first await and a loop of 200 inline awaiter callbacks. The interpreter must report a call-depth fault for the recursion and keep serving shallow calls in the same session after each probe.

An updated GameFrames player can replay the staged directory without installing the .NET 11 runtime on the player machine. Pass `-ModPackageVersion` to `verify.ps1` when testing a player built with the corresponding WindEngine NuGet packages.

```powershell
GameFrames.exe --runtime-async-contracts artifacts/mod-target-frameworks/runtime-async-contracts/replay
```
