# G# gameplay hook

Build both guests with David Obando's G# SDK 0.6.46. Use the .NET 11 SDK and both .NET 10 and .NET 11 Windows x64 runtimes. The gameplay project needs the `WindEngine.Mod.Build` package for the repo version in the local feed. Run these commands from the repository root. [G# SDK release](https://github.com/DavidObando/gsharp/releases/tag/v0.6.46)

```powershell
$replay = 'artifacts/mod-gsharp'
dotnet build tests/WindEngine.Mod.Smoke/GSharp/Guest/GSharpAwards.gsproj -c Release `
    --artifacts-path "$replay/sdk" -o "$replay/net10"
dotnet build tests/WindEngine.Mod.Smoke/GSharp/Guest/GSharpAwards.gsproj -c Release `
    --artifacts-path "$replay/sdk" -o "$replay/net11" -p:GSharpTargetFramework=net11.0
dotnet run --project tests/WindEngine.Mod.Smoke/GSharp/Oracle/GSharpOracle.csproj -c Release `
    --artifacts-path "$replay/sdk" -- "$replay/net10" "$replay/net11"
dotnet run --project tests/WindEngine.Mod.Smoke/GSharp/GSharpGameplay.csproj -c Release `
    --artifacts-path "$replay/sdk" -- "$replay/net10" "$replay/net11"
```

The guests declare `@ModEntry` and `@ModCallback` in G#. Each callback wraps the woven C# gameplay hook. Both builds keep the same assembly name, hook identifier and package settings, with the replacement applying a different score multiplier. The rules copy a data struct, deconstruct a tuple, and iterate a native G# slice. The packaged `Gsharp.Runtime.Values.dll` constructs a generic value type whose constructor initializes the receiver through `initobj`.

The .NET 11 CLR oracle loads the two builds in separate contexts and checks awards of 27 and 28 for the first build and 31 and 36 for the replacement. The .NET 10 gameplay host verifies that the two packages have different SHA-256 hashes and module IDs. It loads their DLLs into the same slot and checks the same four awards. After unloading, one original award brings the total to 136. Pass `-p:ModPackageVersion=<version>` to the guest builds and gameplay project to use the same WindEngine SDK packages.

Build the gameplay host with `-p:IncludeConformanceProbe=true` to also run the existing conformance adapters in the same player. Pass `--probe <guest.dll> <adapter.dll>` and append `gc` for cases that require explicit garbage collection. Append `extended-system` followed by the private dependency DLL paths to run a case with WindRunner's expanded instruction and time limits and its system-information bindings.

To replay against the published Windows x64 NativeAOT host, build both guests with the chosen WindEngine SDK version and reuse their output directories.

```powershell
$version = '0.1.0-mod.compat.20261205.2'
dotnet publish tests/WindEngine.Mod.Smoke/GSharp/GSharpGameplay.csproj -c Release -r win-x64 `
    --artifacts-path "$replay/native-sdk" -o "$replay/player" -p:PublishAot=true `
    -p:RuntimeFrameworkVersion=10.0.15 "-p:ModPackageVersion=$version" -p:IncludeConformanceProbe=true
& "$replay/player/GSharpGameplay.exe" "$replay/net10" "$replay/net11"
```
