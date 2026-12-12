# Loopback TCP guest smoke

The host runs the same compiled .NET 10 and .NET 11 guest DLLs through a standalone `ModSession` and through `Application.OnUpdate` in a headless WindEngine game. A real CLR `TcpClient` connects to each guest's granted listener on `127.0.0.1` and exchanges bytes across separate callbacks. The guest checks partial reads into both byte-array and `Memory<byte>` slices. The host checks the sliced reply and end of stream.

The suite also checks default denial, exact endpoint grants, the grant's snapshot semantics, socket errors against the CLR on the host platform, cancellation token identity for pending accept and read, listener stop, independent sessions, failed replacement, successful reload on the same port, and cleanup on unload. The guest verifies that an external socket continuation cannot call the game API with the receiver of a later callback.

## Managed host

Run from the repository root with PowerShell 7, the .NET 11 SDK, and the .NET 10 host runtime.

```powershell
./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify.ps1
```

## Original NKG workload

Pass `-NkgFixtureRoot` to replay the original `ManagedNet10.NkgSmoke.Program.RunHostingWebDebugStartSmoke` entry with its eight pinned dependencies. The script checks all nine hashes and emits a separate callback wrapper that calls the original method. The fixture grants the port requested by the original workload, `127.0.0.1:5067`. It checks that the port is released when the original method returns. The port must be free at the beginning of the run. [Pinned fixture preparation](../CoreClrContracts/README.md) · [Pinned DLL hashes](../CoreClrOracle/upstream-baseline.json)

The same replay then loads a separate guest wrapper that starts the pinned `GameDebugHost` on an ephemeral loopback port. A CLR HTTP client sends `GET /_nkg/debug/health` while ordinary host callbacks allow the guest to process the connection. The test requires HTTP 200, JSON `status` equal to `ok`, an ISO timestamp in `capturedAt`, and a refused connection after disposal.

```powershell
./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify.ps1 -NkgFixtureRoot artifacts/coreclr-contracts
```

Use `-FrozenRunner` with a prior packed `WindRunner.dll` to reproduce its `Cannot construct 'System.Net.Sockets.TcpListener'` diagnostic against the same guest and dependency files.

## NKG snapshot stream

The opt-in managed replay requests the original NKG `GET /_nkg/debug/stream` route using HTTP/1.1 and `Accept: text/event-stream`. It checks the negotiated response and reads three snapshots emitted by real NKG runtime updates. The host also checks health before opening the stream and confirms that the listener refuses connections after teardown. Both processes use an ephemeral IPv4 loopback port.

```powershell
./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify-nkg-stream.ps1 -NkgFixtureRoot artifacts/coreclr-contracts -ModPackageVersion <version>
```

The script preserves the input and backend hashes, raw SSE event data, and process diagnostics. The replay requires three snapshots from both runtimes to pass. Package `0.1.0-mod.views.g959a41c4e1e94254b501005d54272f97.1` passes health and fails before the stream sends headers because `BoundedChannelOptions` construction is unavailable. The report retains the stream error when guest teardown also fails. [Pinned NKG stream route](https://github.com/NKG-Studio/NKGGameFramework/blob/45c5ee75fec8dbeddaf2c617f7fcdecd90aa0329/src/NKGGameFramework.Hosting/Diagnostics/GameDebugHost.cs#L350-L408)

Stage the guest once to compare players with identical inputs.

```powershell
$stream = ./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify-nkg-stream.ps1 `
    -NkgFixtureRoot artifacts/coreclr-contracts -PrepareOnly -OutputDirectory artifacts/nkg-stream/staged
./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify-nkg-stream.ps1 `
    -StagedGuestDirectory $stream -GamePlayer artifacts/loopback-tcp/win-x64/LoopbackTcp.exe `
    -NkgProofDirectory artifacts/loopback-tcp/nkg -LoopbackGuestDirectory artifacts/loopback-tcp/guests `
    -OutputDirectory artifacts/nkg-stream/native -Standalone -GameRuns 3
```

`-GamePlayer` accepts a managed player DLL or a published NativeAOT Windows x64 executable. The verifier records the player hash and checks the PE machine, CLI header, and dynamic code support for a native player. The optional proof and loopback directories come from `verify.ps1` and exercise the original NKG startup, the separate health guest, and the staged .NET 10 and .NET 11 TCP guests. Pass `-ContractManifest` with a tab-separated replay manifest to dispatch the staged adapters through the same player's `Application.OnUpdate` and compare their stdout against desktop CLR.

## NativeAOT host

Pass `-PublishNative` on a Windows x64 machine with the NativeAOT toolchain to publish one host executable. The script runs the same managed and native replay modes with the independently built guest DLLs. Pass `-ModPackageVersion` to use the exact `WindEngine.Mod` and `WindEngine.Mod.DotNet` version from a configured NuGet feed.

```powershell
./tests/WindEngine.Mod.Smoke/LoopbackTcp/verify.ps1 -PublishNative -NkgFixtureRoot artifacts/coreclr-contracts
```

The default output directory is `artifacts/loopback-tcp`. Each host mode and NKG replay has its own log. Use `-OutputDirectory` to retain a separate run.
