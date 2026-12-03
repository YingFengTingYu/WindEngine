# Numeric conversions

Run the same compiled .NET 10 guest DLL on desktop CoreCLR and the Wind interpreter. Each conversion runs in a separate non-inlined method so the JIT receives the integer at execution time. The fixture reports the raw floating-point bits and checked overflow outcomes.

```powershell
$verify = './tests/WindEngine.Mod.Smoke/NumericConversions/verify.ps1'
& $verify
& $verify -ModPackageVersion '0.1.0-mod.discovery.g4ed0a1680e7d46baa1f8123f2ff5a78c'
& $verify -LeanClrFixtureRoot 'artifacts/coreclr-contracts'
```

The second command requires the existing package in the local NuGet feed and exits with a mismatch on the four rows below. Pass `-LeanClrFixtureRoot` to record the pinned upstream CLI as a third runtime. Each invocation writes the DLL hashes, observations, and process logs under `artifacts/numeric-conversions/`.

| Conversion | Packaged Wind bits | Desktop CoreCLR and current Wind bits |
| --- | --- | --- |
| `conv.r4` from `2^60 + 2^36 + 1` | `5d800000` | `5d800001` |
| `conv.r4` from `-(2^60 + 2^36 + 1)` | `dd800000` | `dd800001` |
| `conv.r4` from 64-bit native integer `2^60 + 2^36 + 1` | `5d800000` | `5d800001` |
| `conv.r.un; conv.r4` from `2^63 + 2^39 + 1` | `5f000000` | `5f000001` |

The CLR importer treats adjacent `conv.r.un` and `conv.r4` instructions as an unsigned conversion directly to single precision. The fixture also checks a separate `conv.r8`, including `conv.r.un; conv.r8; conv.r4` within one method, where the intermediate double rounds to the single-precision midpoint. [CoreCLR importer](https://github.com/dotnet/runtime/blob/v10.0.8/src/coreclr/jit/importer.cpp#L7577-L7583)

Upstream LeanCLR at `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` matched the direct signed conversions. It interpreted `conv.r.un` operands as signed, returned `0x8000000000000000` for the checked unsigned conversion of `2^64`, and raised `OverflowException` for `conv.ovf.u2` of `-0.75`.
