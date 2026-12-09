# LeanCLR managed conformance

This runner compares WindEngine's mod VM with the desktop CLR on the four assemblies selected by LeanCLR's own managed test program. It builds the original projects in Debug configuration against their bundled Mono references. This exercises external tests independently of the WindEngine game and language fixtures. [Upstream runner](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed/RunTests/Program.cs)

## Run

Use PowerShell 7, a .NET 10 runtime and a compatible SDK. The pinned upstream ILTests build invokes a Windows ILAsm executable. Run from the repository root.

```powershell
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite CoreTests,CorlibTests,AotTests,ILTests
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -GrantedProfile -ReferenceDirectory artifacts/leanclr-conformance/results
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Filter 'TC_unbox_any' -Strict
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Filter 'LoopCallInvoke' -ExtendedBudget -Strict -OutputDirectory artifacts/leanclr-conformance/extended-budget
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite CorlibTests -Filter '::Collect1()' -ExplicitGc -Strict -OutputDirectory artifacts/leanclr-conformance/explicit-gc
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite CorlibTests -Filter 'TC_System_Environment::' -SystemInformation -Strict -OutputDirectory artifacts/leanclr-conformance/system-information
```

The default suite is CoreTests. `-GrantedProfile` selects all four suites by default, enables the additional capabilities and writes to `results-granted`. The first invocation downloads and verifies the archive. Further invocations reuse it and compile the WindEngine runner from current project references. Use `-OutputDirectory` to retain multiple sets of results. A completed comparison writes a report even when differences are present. Add `-Strict` to require every selected case to pass on both runtimes.

The default comparison uses the game's standard execution budget. The separate LoopCallInvoke command raises the limit to five million instructions and five seconds and reuses the same upstream DLLs.
The Collect1 command grants the backend explicit garbage collection for that test.
The Environment command opts into machine and user information for the isolated comparison.
The granted profile combines these options with a package-local file system, private temporary storage and a 100 × 40 virtual console backed by a discard writer.

`-MonoCompatibility` selects legacy runtime behavior independently of the granted capabilities. After preparing the official interpreter with `OfficialCli/compare.ps1`, run `OfficialCli/verify-mono-edges.ps1` for the unsigned floating-point conversion and empty-string backward-search boundaries. It checks the same assembly against the pinned native x64 LeanCLR interpreter, the desktop CLR and both WindEngine VM profiles. The out-of-range unsigned conversion results follow the pinned x64 build, including NaNs and infinities. [LeanCLR conversion helpers](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/interp/execution_helper.h) · [Mono backward-search overloads](https://github.com/mono/mono/blob/mono-4.8.1.0/mcs/class/referencesource/mscorlib/system/string.cs#L2190)
Using `-ReferenceDirectory` reuses the recorded CLR outcomes after checking the target runtime and DLL hashes. This gives both profiles the same reference for scheduler-dependent assertions such as LeanCLR's expectation that `Thread.Yield()` returns false. The VM still executes every selected test again.

## Corpus and license

The pinned revision is `71e023be66f17e98f649c5316903b861a5f852bd`. The GitHub ZIP SHA-256 is `BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B`. The upstream root license is MIT, copyright 2026 Code Philosophy (代码哲学). It permits reuse and redistribution subject to retaining its notice and permission text. The checkout and built test DLLs live under `artifacts/leanclr-conformance`. The Web test copies that license alongside the two upstream DLLs. [Official test source](https://github.com/focus-creative-games/leanclr/tree/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed) · [License](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/LICENSE)

| Assembly | Coverage |
| --- | --- |
| CoreTests | Instruction groups, runtime behavior and regression cases |
| CorlibTests | Framework members, runtime intrinsics and host services |
| AotTests | AOT-facing generics, interfaces and many of the same SharedTests source files compiled into CoreTests |
| ILTests | Handwritten checked-conversion IL assembled by upstream ILAsm |

The four-assembly baseline above uses LeanCLR's standard managed runner. The separate `GcTests` assembly exercises collections, roots, object graphs, finalizers and weak, strong and pinned handles.

## Dedicated GC suite

Run this fifth suite separately to preserve the historical baseline. The second command uses the same DLL bytes and desktop CLR observations as the first.

```powershell
$gcRoot = 'artifacts/leanclr-conformance'
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite GcTests -OutputDirectory "$gcRoot/gc-default"
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite GcTests -GrantedProfile -ReferenceDirectory "$gcRoot/gc-default" -OutputDirectory "$gcRoot/gc-granted"
```

After building the pinned upstream CLI with the [official CLI comparison](OfficialCli/README.md), execute each unchanged GC test in a fresh LeanCLR process.

```powershell
$gcMono = "$gcRoot/source/leanclr-71e023be66f17e98f649c5316903b861a5f852bd/src/libraries/mono-4.5"
dotnet run -c Release --project tests/WindEngine.Mod.Smoke/Conformance/OfficialCli -- --gc-suite "$gcRoot/gc-default/assemblies/GcTests/GcTests.dll" "$gcRoot/official-cli/build/bin/leanrun.exe" $gcMono "$gcRoot/gc-official"
```

On the recorded Windows x64 run, the authorized VM and official LeanCLR each passed all 83 upstream tests. The desktop CLR passed 50. All 83 invoke explicit garbage collection and are denied under the default mod profile. Each row's `Vm` diagnostic records the VM outcome even when the desktop result is classified as `reference-failed`.

To run these profiles against a packed interpreter, pass `-ModPackageVersion <version>` to `verify.ps1` with the version present in the local package feed.

## Results

Each matching `[UnitTest]` method runs with fresh mod state on the VM and in a fresh collectible load context in a separate CLR process. Both receive the same upstream assembly and dependency bytes. A generated adapter calls the unchanged test body and its original assertions. The CLR worker redirects its console for the result protocol. Tests requiring an interactive console can therefore fail on the reference side. A worker termination or timeout is also recorded as a reference failure, and a new worker handles subsequent methods.

Each suite's `cases.jsonl` includes the upstream source path, method, category and both diagnostics. `summary.json` records each tested DLL's SHA-256 and groups outcomes by source directory. Multi-suite runs write `combined.json`, which collapses the repeated SharedTests sources by file and method and identifies differences between the two compiled copies.

The recorded Windows x64 baseline used .NET 10.0.15 and the same official DLL snapshots for both profiles.

| Suite | Entries | Passed on default VM and CLR | Passed on granted VM and CLR |
| --- | ---: | ---: | ---: |
| CoreTests | 2,087 | 2,082 | 2,083 |
| CorlibTests | 496 | 461 | 474 |
| AotTests | 2,074 | 2,070 | 2,070 |
| ILTests | 8 | 8 | 8 |
| Unique source methods | 2,690 | 2,650 | 2,664 |

The default VM explicitly rejected 13 framework access cases and reached its instruction limit on LoopCallInvoke. The granted VM completed all 2,664 methods that passed on this CLR. The remaining 25 methods failed on the reference runtime and one carried an upstream ignore attribute. Reference failures included Mono-specific metadata assumptions, console availability and out-of-range numeric conversions.

| Status | Meaning |
| --- | --- |
| passed | Both runtimes completed the original assertions |
| vm-failed | The CLR passed and the guest VM failed, including unimplemented framework members |
| profile-denied | The CLR passed and the guest loader explicitly rejected a restricted framework call |
| execution-limit | The CLR passed and the guest exceeded the configured execution budget |
| reference-failed | The upstream method failed on this desktop CLR. The separate VM diagnostic is preserved |
| upstream-ignore / upstream-signature | The upstream attribute or test signature excluded execution |
| different-by-assembly | A repeated source method produced different statuses in different assemblies |

The browser verification also downloads the original CoreTests and Common DLLs over HTTP and executes the fixed methods in `browser-cases.txt` on NativeAOT-LLVM. It checks each method on the desktop CLR and VM before staging it. The 32 fixed methods cover 16 source categories, including generic dispatch, expression trees, reflection, interop and exceptions.

The separate `samples/Hello/examples/Hello.Mod/verify.ps1` player test uses the game-specific VmSemantics DLL. It generates the expected values on a CLR matching the Windows target's bit width, loads the same DLL through the package backend and exercises registered game imports. Running both Windows targets on x64 requires the x86 and x64 .NET 10 runtimes.
