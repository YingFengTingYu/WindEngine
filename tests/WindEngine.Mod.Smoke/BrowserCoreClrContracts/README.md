# Browser replay of the 98 .NET 10 guest contracts

This test runs the original 77 Smoke, 15 GC and six API methods selected by LeanCLR's `scripts/dotnet10/aot-contracts.py` at revision `9a8ce810b75da72cc0c0e55c2c21480f9287c64c`. It measures interpreted guest execution inside the published NativeAOT WebAssembly player. LeanCLR's AOT generator, generated method registrations and its native calling ABI require independent upstream tests.

## Replay

From the repository root, with the archived Web site and contract DLLs available, run

```powershell
./tests/WindEngine.Mod.Smoke/BrowserCoreClrContracts/verify.ps1 -Check -CompareProfiles
```

`-PublishedSite`, `-ContractsDirectory` and `-OutputDirectory` accept alternate locations. Use `-PrepareOnly` to generate adapters without Chromium. The optional managed profile comparison loads the product DLLs from the fourth release runner or `-FrozenDirectory`. It can be omitted for a browser-only replay. The script uses `CoreClrOracle/entry-scope.py --list` to check the official selector and join the 98 IDs to the same DLL hashes used for the other hosts. It validates each image's SHA-256 and internal assembly name before selecting the exact parameterless static method in Cecil.

The original `BrowserConformance` page and journal worker feed the three byte arrays to the published `WebModProbe.runConformance(adapter, tests, common)` export. The player's package maps the guest image to its historical `CoreTests.dll` path. Each adapter's sole guest call names the original `ManagedNet10.*` assembly identity and method signature. The third slot holds the player's unmodified `Common.dll`. Its test methods are unused. The callback attribute comes from the staged SDK template. The generated adapter contains a direct call followed by a return. Smoke's private methods use the same direct-call convention as the existing guest contract oracle.

The replay uses one worker, fresh mod sessions and the default backend's per-call limit of 1,000,000 instructions and one second. The varargs rejection contract runs separately in the guest interpreter, which represents an argument cookie as guest numeric data and checks the expected exceptions. Its process does not invoke the desktop CLR's native varargs ABI. The worker records per-method failures, process exits and timeouts independently. Rerunning in the same output directory resumes its journal. Use a fresh directory for fresh timings. `-Check` compares every returned method's status to the saved fourth-release observations.

## Fourth release observations

Chrome 158.0.8127.89 executed all 98 selected methods. The module SHA-256 and release identifier are in [fourth-default.json](fourth-default.json).

| Guest assembly | Selected | Passed | Threw in browser |
| --- | ---: | ---: | ---: |
| ManagedNet10.Smoke | 77 | 73 | 4 |
| ManagedNet10.GcContracts | 15 | 2 | 13 |
| ManagedNet10.ApiContracts | 6 | 5 | 1 |
| Total | 98 | 80 | 18 |

All 18 exceptions reached JavaScript as `Error: C# exception from NativeAOT`. The managed profile probe loaded the matching published NuGet product DLL, replayed the same failing adapter and both package inputs under default permissions, then changed one setting in a fresh session. All 18 reproduced under the default and passed with that single change at the same budget.

| Managed host change | Browser methods that threw | Original requirement |
| --- | ---: | --- |
| `WithExplicitGarbageCollection()` | 14 | Thirteen GC cases and API `TestArrayLayout` request explicit collection or finalization. |
| `WithLayoutPseudoAttributes()` | 2 | Smoke's reflection and explicit-layout cases request projected layout attributes. |
| `WithOptionalPInvokes()` | 1 | The Smoke test catches the missing optional native entry when invoked. |
| `WithCommandLine("ManagedNet10.Smoke.dll")` | 1 | Smoke checks that its assembly name appears in the first argument. The default first argument names the adapter. |

Browser runs with these grants remain unmeasured through this export. The two passing GC contracts exercise exception control flow. The API worker-thread rejection, guest varargs rejection and value-return assertions all passed.

The output directory contains `entries.tsv`, `summary.json`, one `cases.jsonl` receipt per run with 98 rows, and the four groups' raw journals. Each aggregate row records the exact method ID, metadata token, guest and adapter hashes, WASM hash, elapsed time, status and raw diagnostic. With `-CompareProfiles`, `managed-profile-differences.jsonl` adds the independent host exception and result after changing its configuration.

## Opt-in Web test host

The Web smoke build option `IncludeExternalCoreClrContracts=true` embeds the 98 reviewed callback fingerprints and adds `WebModProbe.runExternalCoreClrContract`. Windows and Web test players share the implementation and table. The host checks the callback, suite, selector, original guest and common image before choosing the one permitted setting for that method. The default profile uses the standard mod budget and permissions.

On a published site built with that option, run

```powershell
./tests/WindEngine.Mod.Smoke/BrowserCoreClrContracts/verify.ps1 -ProfileGate -PublishedSite $site -OutputDirectory $results
```

The gate validates the archived fourth-release journals and input hashes, then reuses those adapters to run 98 default cases and 18 single-setting cases on the supplied site. `-DefaultDirectory` selects the reference replay. `-PrepareOnly` generates both plans. The Web smoke script runs the same gate when `-IncludeExternalCoreClrContracts` is selected. Journals under `trusted-default` and `configured` identify the Web module hash, runtime-reported version, requested profile, applied setting, method, guest and adapter. Only the trusted host's exact rejection for that selector counts as `expected-default`. Unrelated guest exceptions, startup failures and browser exits fail the gate.

The fourth-release module predates these opt-in exports. Its verified browser result remains 80/98 in the default profile. The opt-in code was compiled as managed `Web.dll` version `0.0.0-local.webprofileprobe+6e7bc0bf611671f1bd49a76d2e7e55f395baf6af` (SHA-256 `861F6671ADCEA754363C01FAC6EC4199CB2980E93769C679D20A2DB937171A46`). On desktop .NET 10.0.15, the two Web entries reproduced all 98 defaults; the trusted entry returned 80 successes and 18 verified reasons. Each of the 18 then returned successfully with its single setting. Node's four transport tests passed. Executing the opt-in cases in Chromium is pending a new published WASM containing these exports.

For a managed-only verification with restored Web dependencies, generate the plans with `-ProfileGate -PrepareOnly` and run from the repository root

```powershell
$web = 'tests/WindEngine.Mod.Smoke/Web'
$probe = 'tests/WindEngine.Mod.Smoke/BrowserCoreClrContracts'
dotnet msbuild "$web/Web.csproj" '-t:PrepareResources;Compile;CopyFilesToOutputDirectory' -p:Configuration=Release -p:IncludeExternalCoreClrContracts=true -p:Version=0.0.0-local.webprofileprobe -p:WindEngineVersion=0.0.0-local.gaea9d9fc83a645ef8a7693e3a741e17f -m:1
dotnet run --file "$probe/managed-web.cs" -- "$web/bin/Release/net10.0/browser-wasm/Web.dll" "artifacts/mod-conformance-fourth/browser-coreclr-contracts" $results "$results/managed-web.jsonl"
node --test "$probe/transport.test.mjs"
```
