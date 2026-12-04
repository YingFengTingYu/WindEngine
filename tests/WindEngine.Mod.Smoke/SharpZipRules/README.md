# SharpZipLib coin rules

The C# coin mod reads `pickup-rules.zip` from its mod package during `[ModEntry]`. SharpZipLib's `ZipInputStream` skips a notes entry and reads `规则/pickup.txt`. The ZIP and its rule data can be replaced while the game is running. Its pickup bonus composes with the Lua and JavaScript score hooks.

The fixture restores SharpZipLib `1.4.2` using an exact NuGet version range. The script pins the SHA-256 of the original `net6.0/ICSharpCode.SharpZipLib.dll` and uses those bytes as a private mod dependency. The same guest, library, and rule files run on desktop CLR and through the interpreter.

From the repository root, run:

```powershell
pwsh -NoProfile -File tests/WindEngine.Mod.Smoke/SharpZipRules/verify.ps1
```

The script compares CLR observations and publishes and replays the managed Windows x64 CoinGame. It checks all 13 game frames, including the displayed award bar and cumulative score. A damaged CRC rejects the replacement and keeps the 34-point award. The valid replacement increases the award to 39, then 41 after reloading Lua, and the replay finishes at 264 points.

Use `-OracleOnly` for the CLR comparison. Use `-Player` to reuse a game published with `IncludeSharpZipRulesReplay=true` and `-Runner` to reuse a compatible `WindRunner.dll`. To build both against a released SDK, pass `-UsePackagedBackend -WindEngineVersion <version>`. The default output folder is `artifacts/mod-sharpzip-rules`.

The CLR cases cover two valid archives, damaged CRC, invalid and oversized rules, a missing archive entry, and a missing archive. They also compare bytes produced by the built-in code pages and check exceptions for a legacy code page, disabled UTF-7, reserved code page 42, and out-of-range inputs. The game replay registers a host encoding provider that throws on code-page-zero lookup, so it also checks that the interpreter selects its own default encoding. This fixture covers unencrypted deflated entries and rules up to 64 decompressed bytes.
