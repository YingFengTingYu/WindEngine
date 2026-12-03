# Linked CoinGame awards

Run `pwsh -File tests/WindEngine.Mod.Smoke/LinkedModules/CoinGame/stage.ps1` from the repository root with PowerShell 7.4 or newer, the .NET 11 SDK, and the .NET 10 and 11 reference packs. The script emits `CoinAwards.dll` and `CoinAwardRules.netmodule` under `artifacts/mod-linked-modules/coins/mods/net10.0` and `net11.0`. Each manifest declares its external code module in the File table with a verified SHA-1 hash. `fixtures.json` records the staged image hashes and awards. Use `-OutputDirectory` to stage another copy alongside existing packages.

The managed replay also needs the .NET 10 runtime and matching local WindEngine packages for the game. Follow the [game's local package instructions](../../../../samples/Hello.Mod.Game/README.md) with `$modVersion` set to `Version` from `Directory.Build.props`. Run `pwsh -File tests/WindEngine.Mod.Smoke/LinkedModules/CoinGame/verify.ps1` to verify both package switch directions. On Windows, add `-X86Dotnet 'C:/Program Files (x86)/dotnet/dotnet.exe'` to repeat the runs in the x86 .NET 10 player. The script saves console logs and `managed.json` alongside the fixtures.

The manifest entry calls into the linked module to check two packed `(byte, long, byte)` rules after garbage collection. It measures the stride from the byte view, updates the second bonus byte, and checks that the typed view sees the update in the second row. The linked callback wraps the same score hook as Lua and JavaScript. The .NET 10 guest adds 6 points and the .NET 11 guest adds 9. The game verifies the award, cumulative score, original hook calls, and rendered award bar over 12 frames.

| Guest switch | Award before reload | Award after reload | Final score |
| --- | ---: | ---: | ---: |
| .NET 10 to .NET 11 | 34 | 37 | 224 |
| .NET 11 to .NET 10 | 37 | 34 | 218 |
