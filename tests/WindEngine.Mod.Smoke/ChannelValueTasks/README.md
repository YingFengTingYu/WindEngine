# Channel and async iterator ValueTask contracts

The four selectors exercise the pending generic and non-generic `ValueTask` instances returned by Channels and compiler-generated async iterators. Both target frameworks check immediate rejection of a pending `GetResult` and a second pending `AsTask` registration. A consumed channel operation invalidates its token. A completed iterator operation retains its token until an active move or disposal resets it.

Desktop .NET 10.0.15 and 11.0.0 and the current WindEngine runtime pass all eight observations. Pinned LeanCLR passes both `net10.0` iterator selectors and exits with `0xFFFFFFFF` and `System.NotSupportedException` in each channel selector. The recorded LeanCLR runs are under `artifacts/mod-channels/value-tasks/lean.json`.

```powershell
./tests/WindEngine.Mod.Smoke/ChannelValueTasks/verify.ps1 `
    -Runner artifacts/mod-channels/contracts/source-sdk/bin/WindRunner/release/WindRunner.dll
```

Pass `-StagePlayer` to stage the guest DLLs, callback adapters, and x86 desktop CLR output. The generated player manifest is independent of the Channels and AsyncStreams replays.
