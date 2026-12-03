# Upstream LeanCLR .NET 10 CLI observations

The pinned AOT gate selects 98 managed methods from three assemblies. The fourth Wind release ran all 98 on each default-profile player. Windows x64, Windows x86 and Chromium Wasm32 each passed the same 80. The earlier 20-case release and the managed single-setting controls have their own columns or results. Run `python tests/WindEngine.Mod.Smoke/CoreClrOracle/entry-scope.py --check` to verify the report offline. [98-entry scope, replay commands and priorities](entry-scope.md) · [Per-method native observations and receipt hashes](entry-scope-native.tsv)

The Windows x64 `leanrun` built from `coreclr-minimal` at `9a8ce810b75da72cc0c0e55c2c21480f9287c64c` ran 150 of the 153 entries in the WindEngine CoreCLR contract comparison. It returned success for 133 and a guest exception for 17. Every executed entry finished within its 12-second timeout. These observations apply to this native host, its CoreLib 10.0.8, the seven recorded guest images and eight NKG dependencies. [Input and executable hashes](upstream-baseline.json) · [Individual outcomes, elapsed milliseconds and exit codes](upstream-results.tsv) · [Original stdout and stderr for all 150 invocations](upstream-output.jsonl)

| Guest suite | Successful | Guest exceptions | Outside this CLI comparison |
| --- | ---: | ---: | --- |
| Smoke | 81 | 0 | |
| ApiContracts | 5 | 0 | One synthetic varargs rejection uses an invalid native cookie and runs only inside the Wind VM |
| GcContracts | 15 | 0 | |
| GlobalizationContracts | 2 | 1 | |
| LegacySpan | 1 | 0 | |
| NkgSmoke | 29 | 16 | One hosting entry starts a real HTTP listener |
| EngineContracts | 0 | 0 | One entry requires the complete initialize, two ticks and shutdown sequence |

## Reflection and layout

Both upstream Smoke entries `TestReflection` and `TestStructLayoutAttributeOnly` passed in this CLI. Desktop .NET 10.0.15 failed their layout attribute assertion. The physical `ExplicitLayoutProbe` TypeDef specifies explicit layout, packing size 2, class size 32 and Unicode. Its `Right` field has offset 8. Neither owner has a physical `CustomAttribute` row. The same `LayoutProbe.Describe()` image and upstream guest DLL ran in all four configurations. The Wind host invoked the observation through a registered mod callback and captured guest console output. [Observation code](LayoutProbe.cs) · [Raw layout output](layout-observations.txt)

| Reflection on the fixture | Desktop .NET 10.0.15 and Wind default | Upstream LeanCLR / CoreLib 10.0.8 and Wind with layout pseudo-attributes |
| --- | --- | --- |
| `Type.StructLayoutAttribute` | Explicit, pack 2, size 32, Unicode | Explicit, pack 2, size 32, Unicode |
| `type.GetCustomAttribute<StructLayoutAttribute>()` | `null` | Explicit, pack 2, size 32, Unicode |
| `type.IsDefined(typeof(StructLayoutAttribute), false)` | `false` | `false` |
| `type.GetCustomAttributes(typeof(StructLayoutAttribute), false).Length` | 0 | 1 |
| Matching `type.GetCustomAttributesData()` count | 0 | 0 |
| `field.GetCustomAttribute<FieldOffsetAttribute>()?.Value` | 8 | 8 |
| `field.IsDefined(typeof(FieldOffsetAttribute), false)` | `true` | `true` |
| Matching `field.GetCustomAttributesData()` count | 1 | 0 |

All eight output lines match exactly within each column. All four runs print the enum names `Explicit` and `Unicode`. The script compares the observation lines in order with an ordinal string comparison. [Wind host](WindRunner.cs.txt)

## First observed failures

| CLI result | Affected entries | First available evidence |
| --- | ---: | --- |
| Globalization profile assertion | 1 | Windows host ran `InvariantProfile`, which asserts the minimal non-Windows culture is invariant. |
| Dynamic-code capability assertion | 4 | The NKG core/full workloads and two compatibility entries failed the assertion requiring `IsDynamicCodeSupported` to be false. Execution stopped at that assertion. |
| `System.ArgumentException` | 8 | The uninitialized Odin serializer allocation probe and seven private-field probes returned the same exception. Their source allocates the same serializer before the private writes. The exception output contains no stack trace. |
| `OdinSerializer.SerializationAbortException` | 2 | The serializer and sampler round trips reported an inner `ArgumentException` during serialization or deserialization. The separate weak primitive and weak snapshot probes passed. |
| `System.NotSupportedException` | 2 | Both local debug bridge calls reported a missing native `calli` bridge on stderr. |

## Reproduce

Prepare the seven upstream guest assemblies and eight NKG dependencies with the adjacent CoreClrContracts setup. Use the `coreclr-runner` native `leanrun.exe` and the extracted `.NET 10.0.8` BCL from the same pinned revision. The existing legacy-matrix script documents the host build and BCL extraction. PowerShell 7 and the .NET 10 SDK are used below. [Guest preparation](../CoreClrContracts/README.md) · [CLI and BCL preparation](../CoreClrContracts/legacy-matrix.ps1)

```powershell
./tests/WindEngine.Mod.Smoke/CoreClrOracle/compare.ps1 -ReferenceReport artifacts/coreclr-contracts/script-replay/cases.jsonl
./tests/WindEngine.Mod.Smoke/CoreClrOracle/layout.ps1
```

The first command verifies all seven guest image hashes against the supplied 153-row desktop/Wind report and runs each eligible method in a fresh CLI process. Success requires exit code 0 and the CLI's `ok!` marker. `referenceOutcome` carries the value from the supplied desktop/Wind snapshot. A later Wind build can be compared using its own report. The second command reads the PE tables on desktop, runs all four layout observations and checks both pairs. Raw workers and fresh comparison files are written under `artifacts/coreclr-contracts/official-coreclr-oracle`.
