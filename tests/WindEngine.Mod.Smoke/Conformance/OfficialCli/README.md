# LeanCLR CLI comparison

This Windows x64 check exercises every method marked `reference-failed`, `upstream-ignore` or `upstream-signature` in the four desktop reports. It also runs one passing control per suite. The input test DLLs retain their original IL. A small separate entry assembly constructs the upstream test class and calls the selected method. The driver checks each input DLL against the SHA-256 recorded by the original report.

The official executable is `src/tools/leanrun` from commit `71e023be66f17e98f649c5316903b861a5f852bd`. Its CMake build uses the bundled Mono BCL, Windows native host services and a single runtime thread. Upstream calls the public branch `mono-minimal`, formerly `core`. This run covers that source revision and host composition. Standard edition, portable hosts and other operating systems require their own measurements. [Upstream branch and composition descriptions](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/README_EN.md)

## Reproduce

Use PowerShell 7, the .NET 10 runtime, a compatible SDK, and Visual Studio x64 C++ and CMake tools. Point `-ReferenceDirectory` at the complete unfiltered reports produced by the parent verifier. Each suite needs its original DLL snapshot. From the repository root run

```powershell
$suite = @('CoreTests','CorlibTests','AotTests','ILTests')
./tests/WindEngine.Mod.Smoke/Conformance/verify.ps1 -Suite $suite -OutputDirectory artifacts/leanclr-conformance/reference
$compare = './tests/WindEngine.Mod.Smoke/Conformance/OfficialCli/compare.ps1'
& $compare -ReferenceDirectory artifacts/leanclr-conformance/reference
```

The current-source run builds the official CLI incrementally with up to two C++ jobs and executes one child at a time. For the historical run, supply `-PublishedPackage -PackageDirectory artifacts/packages` and retain the exact local packages named in the script. The script verifies the NuGet archives and the managed DLLs copied into the runner. These test processes use the managed backend that ships in the native player package. Native player execution is covered separately by the release smoke tests.

Outputs go under `artifacts/leanclr-conformance/official-cli/current` or `published`. Per-method stderr, stdout and exit codes are available in `workers` and `cases.jsonl`. `published-vs-current.tsv` pairs the original desktop status, pinned package, current desktop, freshly run official interpreter, current default, granted and granted-with-Mono outcomes. The paired outcome compares whether the upstream assertion passed. The JSONL records distinguish different exceptions in a shared failure. Processes use redirected input and output without an attached terminal and have a twenty-second wall-clock timeout.

## Published evidence

The committed `published-baseline.json` records the actual package binaries for `0.0.0-local.gd55342d9830b4eab8996396d86e42b8a`, DLL hashes, controls, method identities and outcomes. It covers 25 unique desktop-reference failures across 29 suite entries. The official executable passed 24, the published Wind default and granted configurations passed zero, and all four positive controls passed across engines. The two console tests depend on the host. In this run the official CLI passed `KeyAvailable_ReadWithoutThrow` and failed the upstream assertion on `TreatControlCAsInput_ToggleWithoutThrow`. The separately ignored Span case only executes `Assert.True(true)`. [Upstream Span fixture](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed/CorlibTests/Intrinsic/TC_Syste_Span.cs)

The assembly-name case requests the weakly named `CorlibTests, Version=1.0.0.0` while the test DLL manifest declares `0.0.0.0`. The official CLI finds the already-loaded assembly by simple name. The published Wind package and .NET 10 throw `FileNotFoundException` on that version mismatch. [Upstream assembly resolution](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/runtime/vm/assembly.cpp#L42-L53)

The second assembly case calls `BinaryFormatter.Serialize`, rewinds a `MemoryStream`, and calls `Deserialize`. Its serializable root is a guest `LaunchOption` containing `Path = "CorlibTests"` and a `Dictionary<string,string>` with one entry mapping `"test"` to `"test"`. The assertions compare those two values after cloning. The official interpreter passed this round trip, .NET 10 raised `PlatformNotSupportedException`, and the published Wind package rejected construction of `BinaryFormatter`. [Upstream test fixture](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed/CorlibTests/InternalCall/TC_System_Reflection_Assembly.cs)

A separate Windows run with Unity's Mono 6.13.0 JIT loaded the identical CorlibTests DLL and invoked these two upstream methods. Both passed. Traditional Mono's assembly-name comparison also special-cases version `0.0.0.0` on either side. Other requested versions, signing identities and loader modes have separate binding rules. [Mono loader source](https://github.com/mono/mono/blob/main/mono/metadata/assembly.c)

## Source comparison on December 3, 2026

For the same 25 unique desktop-reference failures, the source build passed 15 in the default profile, 16 with granted capabilities and 24 with granted capabilities plus `WithMonoCompatibility()`. The official CLI also passed 24. Each method had the same pass/fail outcome in the Mono profile and the official CLI. Both failed `TreatControlCAsInput_ToggleWithoutThrow`. The official CLI reached a failed assertion while Wind rejected the console property getter. The ignored placeholder and all four positive controls passed on each runner. The source VM DLL had SHA-256 `40EE44FDE0DA500ED5167E13901F20518DA195D790EA829E9841A98BC137E393`. [Recorded per-method comparison](verified-mono.tsv)

## Original upstream four-suite run

After building `leanrun` with `compare.ps1`, run `./tests/WindEngine.Mod.Smoke/Conformance/OfficialCli/full-suite.ps1` with the same `-ReferenceDirectory`. This script compiles the upstream `RunTests/Program.cs` and `AssemblyInfo.cs` unchanged against Mono and the saved DLLs. A zero-argument adapter calls the original `Main(string[])` because the pinned CLI requires a parameterless entry. The upstream program discovers and invokes CoreTests, CorlibTests, AotTests and ILTests in one process. Its discovery checks `IgnoreTest` on the containing type, so it includes the method-level Span placeholder. [Upstream discovery code](https://github.com/focus-creative-games/leanclr/blob/71e023be66f17e98f649c5316903b861a5f852bd/src/tests/managed/RunTests/Program.cs)

The Windows native-host CLI reported **4,662 passed and 3 failed across 4,665 executions**. Failures were `TC_System_Console.TreatControlCAsInput_ToggleWithoutThrow` (assertion), `TC_System_Reflection_AssemblyName.ResolveArgumentsInternal` (`MissingMemberException`) and `TC_WideReturns.ErrorPropagation` (`ArithmeticException`). The latter two passed on desktop .NET 10 and Wind's default and granted profiles in the original reports. The upstream executable printed its failure summary to stderr and returned process exit code zero. Local raw `stdout.log`, `stderr.log` and the exit code are under `artifacts/leanclr-conformance/official-cli/full-suite`. [Recorded upstream result and input hashes](full-suite-baseline.json)

## Scope of the public mono-full branch

The pinned `mono-minimal` commit `71e023b` and `mono-full` commit `49e4dae` have identical Git trees for all 579 files under `src/tests`. That includes the original four suites, their runner and shared fixtures, all 15 files in GcTests and all 11 in calli. The 39 runtime regression files and four console-output files also match. The Mono library directory (292 files), interpreter sources, CLI, native host and platform providers share their respective tree IDs. The full branch adds zero managed fixtures or platform tests at these revisions. [Recorded tree IDs and counts](mono-branches.json)

Of 1,670 repository files, 1,669 have the same path, mode and blob ID. The only difference is a CMake probe for `unistd.h`, used by the minimal commit to set `HAVE_UNISTD_H` on bundled zlib sources where the header exists. The Windows MSVC cache used for the measured CLI recorded an empty result for this probe. Those executions apply to the shared test inputs on a Windows native, single-threaded Mono host. The public `mono-full` preset also selects this host. Other host adapters, operating systems and zlib configurations require separate execution evidence. [Pinned CMake configurations](https://github.com/focus-creative-games/leanclr/blob/49e4daefab2afd9629fe7987d34ed7bc53eda596/src/runtime/CMakePresets.json)

Run `./tests/WindEngine.Mod.Smoke/Conformance/OfficialCli/compare-mono-branches.ps1` to regenerate the counts, complete per-path blob manifest and CMake diff under `artifacts/leanclr-conformance/mono-full-49e4dae`. The script fetches commit and tree objects plus the two CMake blobs.
