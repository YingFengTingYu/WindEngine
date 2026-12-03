# Odin serialization and WebDebug follow-up

This managed comparison uses the pinned `ManagedNet10.NkgSmoke.dll` and its NKG and Odin dependencies from the .NET 10 contract suite. The guest SHA-256 is `618CAF9D9470F1F8197CA540E15A2417B0C04B9EB5D4126337BA37F4C971A4F5`. Each entry runs in a fresh VM and an isolated desktop .NET 10.0.15 load context.

| Upstream entry | Desktop CLR | Wind at 5 million instructions | Wind at 50 million instructions |
| --- | --- | --- | --- |
| `RunOdinSerializerRoundTripSmoke` | Passed | Passed the binary, Base64 and JSON round trips | Passed |
| `RunSamplerOdinRoundTripProbe` | Passed | Passed the sampler snapshot round trip | Passed |
| `RunDiagnosticsWebDebugSmoke` | Passed | Instruction limit | Passed |
| `RunCoreWorkloadSurfaceSmoke` | Requires dynamic code to be unavailable | Instruction limit | Passed |
| `RunFullWorkloadSurfaceSmoke` | Requires dynamic code to be unavailable | Instruction limit | Passed |

At 50 million instructions the VM completed all five entries. The original diagnostics workload started and stopped an in-memory WebDebug recording, read the recorded dump and successfully analyzed it. Its analysis path builds a `ReadOnlySpan<string>` from the framework's `InlineArray5<string>` to join its output text. The desktop CLR stopped the combined workloads at the upstream `RuntimeFeature.IsDynamicCodeSupported` assertion before reaching diagnostics. The 5-million-instruction runs used the runner's default 5-second deadline, and the diagnostic runs used 60 seconds.

The independent fixtures passed 12 metadata cases and 24 inline-array and memory cases. The CLR comparisons include field visibility, array reflection, init-only setters, UTF-16, stream decoding, numeric parsing and the sizes of all 15 public .NET 10 fixed-length inline arrays. The array checks cover copied reference slots, nested value slots, boxed copies and joined spans. The VM rejected an identically named guest type, out-of-bounds element access and byte reinterpretation of reference slots. Separate VM cases rejected writes to literal strings, metadata strings, published interned strings and the terminating code unit. A guest can fill a freshly constructed string through its own pointer until the VM publishes its text. A published value and all existing pointers to it become read-only. The Mono `TC_Reflection` and `Bug_GetParameterName` fixtures passed all 18 cases.

After preparing the official fixtures with `verify.ps1`, run a reproduction from the repository root. The instruction and time limits below apply only to this diagnostic run.

```powershell
$project = 'tests/WindEngine.Mod.Smoke/CoreClrContracts/CoreClrContracts.csproj'
$suite = 'artifacts/coreclr-contracts'
dotnet run --project $project -c Release -- $suite --filter RunDiagnosticsWebDebugSmoke --instructions 50000000 --seconds 60 --output "$suite/odin-diagnostics-replay"
dotnet run --project $project -c Release -- $suite --metadata-fixture --output "$suite/odin-metadata-replay"
dotnet run --project $project -c Release -- $suite --inline-fixture --output "$suite/odin-memory-replay"
```
