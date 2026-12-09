# Build the DLL used by the Windows and browser replays

Run from the repository root in PowerShell 7.4 or later. Use the same five local NuGet packages as the player. The [Windows package instructions](../../../LinkedModules/Windows/README.md) show how to record their version and SHA-256 hashes. Set `$sdk` to the directory containing that receipt as `sdk.json`. The assembly stream fixture uses the pinned source archive from the [CoreCLR comparison](../../../CoreClrContracts/README.md).

```powershell
$tests = 'tests/WindEngine.Mod.Smoke'
$web = "$tests/Web/LinkedGameplay"
$sdk = (Resolve-Path 'artifacts/mod-sdk-native-validation-20261204-9').Path
$version = (Get-Content "$sdk/sdk.json" -Raw | ConvertFrom-Json).version
$work = [IO.Directory]::CreateDirectory('artifacts/mod-guest-contracts').FullName
& "$tests/AssemblyStreams/verify.ps1" -ManagedOnly -OutputDirectory "$work/streams"
dotnet build "$web/GuestContracts/GuestContracts.csproj" -c Release --artifacts-path "$work/guest-build" -o "$work/guest" `
    "-p:ModPackageVersion=$version" "-p:FixtureDataFile=$work/streams/source/out/assembly-stream/FixtureData.g.cs" `
    "-p:FallbackDataFile=$work/streams/FallbackData.g.cs" "-p:TaskCacheImage=$work/streams/task-cache/TaskCacheFixture.dll"
```

The guest embeds the assemblies used to test collectible contexts, so the browser can run the same DLL from an HTTP response. The following commands build an x64 reference game. Reuse an existing publish with the two replay options enabled when available.

```powershell
dotnet publish samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj -c Release -r win-x64 -p:PublishAot=true `
    "-p:WindEngineVersion=$version" -p:IncludeGuestContractsReplay=true -p:IncludeSharpZipRulesReplay=true `
    --artifacts-path "$work/game-build" -o "$work/player"
$player = "$work/player/Hello.Mod.Game.exe"
& $player --guest-contracts "$work/guest/GuestContracts.dll"
```

Generate the three ZIP rule packages with the [SharpZipRules verifier](../../../SharpZipRules/README.md). After staging the linked game bundle, add the reference output to its manifest. The staging script executes the native player with the same guest and ZIP bytes it copies to the browser.

```powershell
$bundle = "$work/portable-bundle"  # Output directory from LinkedGameplay/stage.ps1
$manifest = Get-Content "$bundle/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
$manifest.guestCapabilities = & "$web/stage-guest-capabilities.ps1" -SdkDirectory $sdk `
    -SharpZipDirectory 'artifacts/mod-sharpzip-rules/replay' -OutputDirectory $bundle -WindowsPlayer $player `
    -WindowsAssets "$work/game-build/obj/Hello.Mod.Game/project.assets.json","$work/game-build/obj/Gameplay/project.assets.json" `
    -GuestContracts "$work/guest/GuestContracts.dll"
$manifest | ConvertTo-Json -Depth 20 | Set-Content "$bundle/manifest.json" -Encoding utf8
```

Use the [linked replay commands](../README.md) to publish and verify the bundle in both browsers.
