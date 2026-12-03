"""Map the pinned upstream 98-entry AOT gate to recorded Wind mod-host runs."""

import argparse
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import re
import sys
from urllib.request import urlopen


HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
CACHE = REPO / "artifacts/coreclr-contracts"
REVISION = "9a8ce810b75da72cc0c0e55c2c21480f9287c64c"
GIT_URL = f"https://github.com/focus-creative-games/leanclr/blob/{REVISION}"
RAW_URL = f"https://raw.githubusercontent.com/focus-creative-games/leanclr/{REVISION}"
HARNESS = "scripts/dotnet10/aot-contracts.py"
SUITES = {"Smoke": ("private", 77), "GcContracts": ("public", 15), "ApiContracts": ("public", 6)}
BLOBS = {
    HARNESS: "8688ae058a0a4665d4d3551e091665efb481bf95",
    "Smoke": "58b0f4a76a5755f2f07070d9154b5d362413418a",
    "GcContracts": "ab41b7c04f22b53cf9607a839e5538f0ca06b717",
    "ApiContracts": "5313df3d3aa45bcdffa1d4a624b43af1f54921f8",
}

# Original methods in the recorded 20-case player manifest. Its other ten rows
# are one Smoke wrapper and nine NkgSmoke methods, outside the upstream selector.
PUBLISHED = {
    "Smoke": {"TestInlineArrayValueAndReferenceLayouts", "TestAsyncCompletedAwaitCreateOnly",
              "TestAsyncCreateOnly", "TestRuntimeTypeHandleViews", "TestCustomAttributeDataOnly",
              "TestStaticInterfaceDispatch", "TestRuntimeHelpers"},
    "GcContracts": {"TestDeadEphemeronCycle", "TestLiveEphemeronChain", "TestInlineArrayReferences"},
    "ApiContracts": set(),
}
PRIOR_SDK = "0.0.0-local.gcecb45b69937417ea20cd7640413ec21"
FULL_SDK = "0.0.0-local.gaea9d9fc83a645ef8a7693e3a741e17f"
SNAPSHOT = HERE / "entry-scope-native.tsv"
RIDS = ("win-x64", "win-x86", "browser-wasm")
OUTCOMES = {
    "win-x64": {"passed": 80, "profile-denied": 15, "assertion-failed": 3},
    "win-x86": {"passed": 80, "profile-denied": 15, "assertion-failed": 3},
    "browser-wasm": {"passed": 80, "browser-failed": 18},
}

# Only cited, known behavioral overlaps. They never count as an execution of
# the named upstream entry. All VmSemantics citations are part of the 23-case player run.
PROBES = {
    "TestSpan": ("spans", "Integer stackalloc and element access only; the four-call parent was not selected."),
    "TestSpanStackalloc": ("spans", "Writes and reads a stack-allocated integer span with different values."),
    "TestSpanStackallocInitializer": ("spans", "Stack allocation and indexing; the original initializer is untested here."),
    "TestInlineArrayStructLayout": ("inline", "Value writes and copies; the original adjacent tail field is untested here."),
    "TestPrepareMethodDoesNotExecute": ("prepare", "A prepared method is called; the initializer and invalid-handle assertions are separate."),
    "TestTypedReferenceRoundTrip": ("typedref", "Type check, mutation through an alias and wrong-type rejection on a different guest."),
    "TestReflection": ("reflection", "Explicit-layout metadata and invocation only; the combined original entry was not selected."),
    "TestStructLayoutAttributeOnly": ("reflection", "Explicit layout and field offsets on a different guest and metadata profile."),
    "TestReflectionInvokeMethodOnly": ("reflection", "Invokes a guest method by reflection; the upstream overload and ctor checks are separate."),
    "TestArrayLayout": ("arrays", "Rectangular arrays, custom lower bounds and indexing; the original post-GC clone is separate."),
    "TestSpanAndCollections": ("spans", "Stackalloc, Fill and element replacement only; the upstream collection assertions are separate."),
    "TestFinalizer": ("mono-finalizer", "Finalizer callback/delivery on a different Mono-targeted guest."),
    "TestFinalizerClosure": ("mono-finalizer", "Finalizer delivery only; the self-collecting closure and twelve-object batch are separate."),
    "TestValueTypeReferences": ("mono-struct", "GC-visible references in value-type elements on a different guest."),
}
LINKS = {
    "spans": ("SpanCases", "../Guests/VmSemantics/SpanCases.cs"),
    "inline": ("TestInlineArrayValueAndReferenceLayouts", f"{GIT_URL}/src/tests/managed-net10/ManagedNet10.Smoke/Program.cs#L908"),
    "prepare": ("TestRuntimeHelpers", f"{GIT_URL}/src/tests/managed-net10/ManagedNet10.Smoke/Program.cs#L933"),
    "typedref": ("IndirectCases", "../Guests/VmSemantics/IndirectCases.cs"),
    "reflection": ("ReflectionCases", "../Guests/VmSemantics/ReflectionCases.cs"),
    "arrays": ("ArrayCases", "../Guests/VmSemantics/ArrayCases.cs"),
    "mono-finalizer": ("TC_GC_Finalizer", "../Conformance/OfficialCli/native-mono-cases.txt#L25"),
    "mono-struct": ("TC_GC_ValueTypes", "../Conformance/OfficialCli/native-mono-cases.txt#L35"),
}
HOST = {
    "TestHardwareFallbackAndUtf8Count": "ISA feature policy and UTF-8",
    "TestPrepareMethodDoesNotExecute": "preparation and empty method handle",
    "TestRuntimeHelpers": "execution-stack limit and method preparation",
    "TestUnsupportedNativeEntry": "optional P/Invoke; default rejection recorded",
    "TestThreadingSubset": "thread/task policy",
    "TestCurrentThreadOnly": "guest thread identity",
    "TestWorkerThreadRejected": "worker-start policy",
    "TestVarargsRejected": "VM-only invalid-cookie rejection",
    "TestStructLayoutAttributeOnly": "layout pseudo-attribute opt-in",
    "TestReflection": "layout pseudo-attribute opt-in",
    "TestStructReturn": "guest value return; no proof of a generated native return ABI",
}


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def upstream(path, expected_hash, root):
    local = root / path
    if local.exists():
        data = local.read_bytes()
    else:
        with urlopen(f"{RAW_URL}/{path}", timeout=30) as response:
            data = response.read()
    digest = hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()
    if digest != expected_hash:
        raise ValueError(f"Unexpected upstream Git blob for {path}: {digest}")
    return data.decode("utf-8-sig")


def entries(root):
    upstream(HARNESS, BLOBS[HARNESS], root)
    selected = {}
    for suite, (visibility, count) in SUITES.items():
        file = f"src/tests/managed-net10/ManagedNet10.{suite}/Program.cs"
        source = upstream(file, BLOBS[suite], root)
        matches = list(re.finditer(rf"{visibility} static void (Test\w+)\(\)", source))
        if len(matches) != count:
            raise ValueError(f"Upstream selected {len(matches)} entries from {suite}, expected {count}")
        for match in matches:
            name = match[1]
            key = f"ManagedNet10.{suite}.Program::{name}"
            if key in selected:
                raise ValueError(f"Duplicate selector {key}")
            line = source.count("\n", 0, match.start()) + 1
            selected[key] = (suite, name, f"{GIT_URL}/{file}#L{line}")
    return selected


def verify_manifest(directory, hashes):
    lines = (directory / "cases.tsv").read_text(encoding="utf-8-sig").splitlines()
    keys = [(row.split("\t", 2)[0], row.split("\t", 2)[1]) for row in lines]
    nongate = {("Smoke", "HostBridgeWrapperSmoke.Run")}
    nongate.update(("NkgSmoke", "Program." + name) for name in (
        "RunRuntimeFeatureCompatibilitySmoke", "RunValueTaskCompatibilitySmoke", "RunExceptionCompatibilitySmoke",
        "RunReflectionConstructorEnumNullSmoke", "RunLinqGenericChainSmoke", "RunOdinSerializerPrimitiveProbe",
        "RunOdinSerializationUtilityWeakPrimitiveProbe", "RunOdinSerializerPrivateFormatJsonFieldSetProbe",
        "RunOdinSerializationUtilityWeakSnapshotProbe"))
    expected = nongate | {(suite, "Program." + name) for suite, names in PUBLISHED.items() for name in names}
    if len(keys) != len(expected) or set(keys) != expected:
        raise ValueError(f"Expected the complete 20-entry player manifest in {directory}")
    for suite, names in PUBLISHED.items():
        observed = {name.removeprefix("Program.") for group, name in keys if group == suite and name.startswith("Program.Test")}
        if observed != names:
            raise ValueError(f"Different set of upstream entries in {directory}: {suite}")
        if names:
            image = directory / f"ManagedNet10.{suite}.dll"
            if hashlib.sha256(image.read_bytes()).hexdigest().upper() != hashes[suite]:
                raise ValueError(f"Unexpected guest image {image}")


def read_receipts(specifications, selected, hashes):
    platforms = {}
    for spec in specifications:
        rid, separator, path = spec.partition("=")
        if not separator or rid not in {"win-x64", "win-x86", "browser-wasm"} or rid in platforms:
            raise ValueError(f"Expected one RID=cases.jsonl per platform, got {spec}")
        path = Path(path)
        records = {}
        player_hashes = set()
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            record = json.loads(line)
            key = record["name"]
            if key in records or key not in selected:
                raise ValueError(f"Unrecognized or duplicate selector: {key} in {path}")
            suite, method, _ = selected[key]
            if record["suite"] != suite or record["method"] != method or record["sha256"].upper() != hashes[suite]:
                raise ValueError(f"Receipt guest identity mismatch: {key} in {path}")
            if not re.fullmatch(r"[0-9A-Fa-f]{64}", record["adapterSha256"]):
                raise ValueError(f"Missing data adapter identity for {key}")
            status = record["status"]
            if status not in OUTCOMES[rid] or (status != "passed" and not record["diagnostic"]):
                raise ValueError(f"Missing diagnostic or unexpected status: {key} on {rid}")
            image = record["wasmSha256"] if rid == "browser-wasm" else record["playerSha256"]
            if not re.fullmatch(r"[0-9A-Fa-f]{64}", image):
                raise ValueError(f"Missing published image identity: {key} on {rid}")
            player_hashes.add(image.upper())
            if rid != "browser-wasm":
                if record["runtimeIdentifier"] != rid:
                    raise ValueError(f"Wrong published image identity for {key} on {rid}")
                success = record["exitCode"] == 0 and record["milestone"] == "player-completed"
                if (status == "passed") != success:
                    raise ValueError(f"Unsuccessful process marked passed: {key}")
            records[key] = record
        if set(records) != set(selected) or len(player_hashes) != 1:
            raise ValueError(f"Expected 98 unique observations on one published image: {path}")
        if Counter(r["status"] for r in records.values()) != OUTCOMES[rid]:
            raise ValueError(f"Unexpected frozen receipt totals on {rid}")
        platforms[rid] = (path, records, player_hashes.pop())
    return platforms


def build_snapshot(selected, receipts, hashes):
    if set(receipts) != set(RIDS):
        raise ValueError("A native snapshot requires all three frozen receipts")
    metadata = {"upstream": REVISION, "sdk": FULL_SDK, "profile": "default"}
    for suite in SUITES:
        metadata["guest." + suite] = hashes[suite]
    for rid in RIDS:
        path, _, image = receipts[rid]
        metadata["image." + rid] = image
        metadata["receipt." + rid] = hashlib.sha256(path.read_bytes()).hexdigest().upper()
    adapter_digest = hashlib.sha256()
    lines = []
    for key, (suite, method, source) in selected.items():
        x64, x86, browser = (receipts[rid][1][key] for rid in RIDS)
        source_adapter = browser["adapterSha256"]
        wrapper = x64["adapterSha256"]
        if (wrapper != x86["adapterSha256"] or x64["sourceAdapterSha256"] != source_adapter
                or x86["sourceAdapterSha256"] != source_adapter):
            raise ValueError(f"Different logical adapters for {key}")
        adapter_digest.update(f"{key}\t{source_adapter}\t{wrapper}\n".encode())
        line = source.split("#L")[1]
        lines.append("\t".join([suite, method, line, x64["status"], x86["status"], browser["status"]]))
    metadata["adapterSet"] = adapter_digest.hexdigest().upper()
    header = ["\t".join(["suite", "method", "sourceLine", *RIDS])]
    return "\n".join([*(f"# {k}\t{v}" for k, v in metadata.items()), *header, *lines, ""])


def load_snapshot(hashes):
    lines = SNAPSHOT.read_text(encoding="utf-8").splitlines()
    meta = dict(line[2:].split("\t", 1) for line in lines if line.startswith("# "))
    if (meta["upstream"], meta["sdk"], meta["profile"]) != (REVISION, FULL_SDK, "default"):
        raise ValueError("Unexpected release or backend profile in native snapshot")
    for suite in SUITES:
        if meta["guest." + suite] != hashes[suite]:
            raise ValueError(f"Guest SHA-256 mismatch for {suite}")
    for field in ["adapterSet", *("image." + r for r in RIDS), *("receipt." + r for r in RIDS)]:
        if not re.fullmatch("[A-F0-9]{64}", meta[field]):
            raise ValueError(f"Invalid SHA-256 at {field}")
    selected = {}
    observations = {}
    reader = csv.DictReader((line for line in lines if not line.startswith("# ")), delimiter="\t")
    if reader.fieldnames != ["suite", "method", "sourceLine", *RIDS]:
        raise ValueError("Unexpected native snapshot columns")
    for row in reader:
        suite, method, line = (row[k] for k in ("suite", "method", "sourceLine"))
        key = f"ManagedNet10.{suite}.Program::{method}"
        if suite not in SUITES or not re.fullmatch(r"Test\w+", method) or key in selected or int(line) < 1:
            raise ValueError(f"Invalid selector in snapshot: {key}")
        file = f"src/tests/managed-net10/ManagedNet10.{suite}/Program.cs"
        selected[key] = (suite, method, f"{GIT_URL}/{file}#L{line}")
        observations[key] = {rid: row[rid] for rid in RIDS}
    if Counter(s for s, _, _ in selected.values()) != {s: c for s, (_, c) in SUITES.items()}:
        raise ValueError("Unexpected gate method counts")
    for rid in RIDS:
        if Counter(r[rid] for r in observations.values()) != OUTCOMES[rid]:
            raise ValueError(f"Unexpected native snapshot totals on {rid}")
    return selected, observations, meta


def report(selected, manifests, native, metadata):
    contracts = HERE.parent / "CoreClrContracts"
    aggregate = read_json(contracts / "aggregate.json")
    reference = read_json(HERE / "upstream-baseline.json")
    if aggregate["leanClrRevision"] != REVISION or reference["revision"] != REVISION:
        raise ValueError("Guest inputs and upstream gate must use the same source revision")
    hashes = aggregate["guestSha256"]
    for suite in SUITES:
        if reference["fixtureDlls"]["ManagedNet10." + suite] != hashes[suite]:
            raise ValueError(f"Wind and official CLI fixture hashes differ for {suite}")
    for directory in manifests:
        verify_manifest(directory, hashes)
    baseline = {row["Id"]: row for row in read_json(contracts / "baseline.json")}
    with (HERE / "upstream-results.tsv").open(encoding="utf-8-sig", newline="") as stream:
        cli = {f"{row['type']}::{row['method']}": row["status"] for row in csv.DictReader(stream, delimiter="\t")}
    profiles = read_json(HERE.parent / "BrowserCoreClrContracts/fourth-default.json")
    if profiles["version"] != FULL_SDK or profiles["wasmSha256"] != metadata["image.browser-wasm"]:
        raise ValueError("Managed profile comparison has a different release or associated browser image")
    differences = {key: profile for profile, keys in profiles["differences"].items() for key in keys}
    for rid in RIDS:
        if set(differences) != {key for key, result in native.items() if result[rid] != "passed"}:
            raise ValueError(f"Managed controls do not correspond to the 18 default failures on {rid}")

    rows = []
    counts = Counter()
    desktop = Counter()
    for key, (suite, name, source) in selected.items():
        result = baseline[key]
        if result["Vm"] is not None or result["Outcome"] not in {"both-pass", "reference-diff", "vm-only-pass"}:
            raise ValueError(f"Wind's managed observation changed for {key}: {result}")
        desktop_result = {"both-pass": "Pass", "reference-diff": "Different", "vm-only-pass": "Skipped"}[result["Outcome"]]
        desktop[desktop_result] += 1
        official = {"pass": "Pass", "vm-only": "Skipped"}[cli[key]]
        category = "Exact" if name in PUBLISHED[suite] else "Probe" if name in PROBES else "Unrun"
        counts[category] += 1
        qualifier = HOST.get(name, "")
        if name.startswith("TestCommandLine"):
            qualifier = "guest argv profile"
        if suite == "GcContracts":
            qualifier = "GC/EH"
        if key in differences:
            qualifier = f"Managed control: {differences[key]}"
        note = ""
        if category == "Probe":
            ref, note = PROBES[name]
            label, link = LINKS[ref]
            note = f"[{label}]({link}). {note}"
        outcomes = " | ".join(native[key][rid] for rid in RIDS)
        row = f"| [{name}]({source}) | {desktop_result} | {official} | Pass | {outcomes} | {category} | {qualifier} | {note} |"
        rows.append((suite, row))

    out = [
        "# Upstream .NET 10 AOT gate mapped to Wind mod-host executions", "",
        f"Wind player release `{FULL_SDK}` executed every original method on each of its three default-profile players. **Each player passed 80/98**. The same 18 methods failed on all three. The Windows receivers identified 15 permission denials and three assertion failures. Chromium returned guest exceptions for 18. All 294 calls produced an outcome. [Per-method native receipt snapshot](entry-scope-native.tsv) · [Windows replay](../NativeCoreClrContracts/README.md) · [Browser replay](../BrowserCoreClrContracts/README.md)", "",
        "The pinned upstream harness selects **77 Smoke, 15 GcContracts and 6 ApiContracts methods**. It passes the exact qualified name of each parameterless static method to its generated `aot-tester` process. Native/Wasm and default/optimized rerun those same 98 methods. Generated fallback-manifest checks precede the loop. C ABI, engine lifecycle, generic/EH/return-protocol harnesses, sanitizer diagnostics and bitness/layout rejection have separate acceptance criteria. "
        f"[Pinned selection and runner]({GIT_URL}/{HARNESS}) · [Upstream AOT contract]({GIT_URL}/docs/coreclr-net10-aot-contract.md)", "",
        f"The Wind VM on the Windows x64 managed host passed all **{len(selected)}/{len(selected)}** exact entries. Desktop CLR passed {desktop['Pass']}, differed on {desktop['Different']} and skipped {desktop['Skipped']}. The official Windows LeanCLR CLI passed 97; the forged-cookie negative test was excluded from that comparison. The three comparison DLLs have matching SHA-256s. Upstream's publication supplies source and its CoreLib hash but no hashes for those three AOT gate guest DLLs, so historical upstream AOT binary identity cannot be certified. "
        "[Wind managed observations](../CoreClrContracts/baseline.json) · [Input hashes](../CoreClrContracts/aggregate.json) · [Official CLI observations](upstream-results.tsv)", "",
        f"The earlier release `{PRIOR_SDK}` selected 20 .NET 10 methods with an explicit-GC profile. Each of its three players passed **{counts['Exact']}/98 exact gate entries**. Its other ten selected methods were nine NKG methods and `HostBridgeWrapperSmoke.Run`. The **Earlier 20** column applies to each of these three earlier players. Exact means the original assertions returned. Probe identifies a narrower, cited behavior on a different guest or in another method. Unrun means this historical release supplied no targeted observation. Its {counts['Probe']} probes and {counts['Unrun']} unrun entries remain distinguishable here. "
        "[Recorded player runs](../../../docs/wiki/托管模组兼容性.md#原生玩家) · [Published .NET 10 selector and assertion runner](../CoreClrContracts/CoreClrContractProbe.cs) · [Guest behavior selectors](../Guests/VmSemantics/DifferentialCases.cs)", "",
        "The default Windows x64 and x86 NativeAOT scores come from the published player’s normal callback. The Chromium Wasm32 NativeAOT-LLVM result comes from its conformance entry. Each row has its own data adapter. The replay matched the guest DLL, qualified method, shared source adapter and Windows wrapper across the three receipts. On Windows the final scores and normal exit confirm a successful callback. The browser records the call return or a guest exception. Its exception status carries no Windows-specific classification.", "",
        "The configured managed x64 VM passed 98/98. Separate managed single-factor tests repeated each of the 18 default failures and passed all 18 when the applicable setting was enabled. Fourteen required explicit collection, one optional P/Invoke, one the guest command line and two layout pseudo-attributes. These observations apply to the managed host. The three native columns below record only their own default-profile executions. [Managed comparison runner and profile selection](../CoreClrContracts/README.md) · [Single-factor verification](../BrowserCoreClrContracts/README.md)", "",
        "| Suite | Configured managed VM | Default Win x64 | Default Win x86 | Default Chromium Wasm32 | Earlier exact per player | Guest SHA-256 |", "| --- | --- | --- | --- | --- | --- | --- |",
        *[f"| ManagedNet10.{suite} | {SUITES[suite][1]}/{SUITES[suite][1]} | "
          + " | ".join(f"{sum(native[k][rid] == 'passed' for k, entry in selected.items() if entry[0] == suite)}/{SUITES[suite][1]}" for rid in RIDS)
          + f" | {len(PUBLISHED[suite])}/{SUITES[suite][1]} | `{hashes[suite]}` |" for suite in SUITES], "",
        "| Default player | Published image SHA-256 | Raw cases.jsonl SHA-256 |", "| --- | --- | --- |",
        *[f"| {rid} | `{metadata['image.' + rid]}` | `{metadata['receipt.' + rid]}` |" for rid in RIDS], "",
    ]
    for suite in SUITES:
        out.extend([f"## ManagedNet10.{suite}.Program", "",
            "| Original entry and declaration | Desktop CLR x64 | Lean CLI x64 | Configured Wind managed x64 | Default Win AOT x64 | Default Win AOT x86 | Default Chromium Wasm32 | Earlier 20 | Host/profile dimension | Earlier probe scope |",
            "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |"])
        out.extend(row for group, row in rows if group == suite)
        out.append("")
    out.extend([
        "## Next acceptance runs", "",
        "1. Run the 18 methods under each separately authorized setting in the actual x64, x86 and Chromium players. Retain the default observations alongside those runs. Start with GC tests for interior byrefs, exception roots and finalizer closure, then the argv, layout metadata and optional P/Invoke cases.",
        "2. Test any requested additional host contract at its actual entry point. A sanitizer-enabled build, native calling ABI or engine lifecycle has distinct acceptance criteria listed below.", "",
        "## Host-specific acceptance outside the 98-entry method results", "",
        "| Official invocation or assertion | Scope of upstream evidence | Wind evidence in this map |", "| --- | --- | --- |",
        f"| [`aot-contracts.py --asan`]({GIT_URL}/{HARNESS}) | Windows x64 MSVC AddressSanitizer around the generated default native AOT execution. | Managed exceptions, exit codes and guest assertions are recorded for Wind. A matching sanitizer run on Wind is untested. |",
        f"| [`aot-contracts.py --variant optimized`]({GIT_URL}/{HARNESS}) | Lightweight and packed returns, status-out returns and reference generic sharing, plus the generated fallback manifest. | Wind interprets the guest IL. These LeanAOT guest compilation modes and manifest checks are specific to its generator. |",
        f"| [`aot-contracts.py --target wasm`]({GIT_URL}/{HARNESS}) | The upstream Node runner, an Emscripten build and a matching 32-bit CoreLib, with default or optimized generation. | Wind's published browser results apply to Chromium and its NativeAOT-LLVM host. Node/Emscripten equivalence is untested. |",
        f"| [`scripts/test/aot-features.py`]({GIT_URL}/scripts/test/aot-features.py) and [`engine-contracts.py`]({GIT_URL}/scripts/dotnet10/engine-contracts.py) | Dedicated generics, disabled-generation, EH, return-ABI and C engine-host contracts. These have separate selectors. | The 98-row audit supplies no end-to-end result for those entry points. Linux ARM64, UBSan, Android or a game editor launch each require separate receipts. |", "",
        "## Reproduce", "",
        "Run `python tests/WindEngine.Mod.Smoke/CoreClrOracle/entry-scope.py --check` from a clean checkout. It uses the checked-in per-method native snapshot, the managed and CLI observations, and the frozen managed single-factor comparison. No archive, network, player build or diagnostic dump is required. Use `--verify-upstream` to additionally check the fixed official selector and three guest source blobs by Git identity. Use `--list` for the 98 qualified IDs and guest hashes. Use `--player-manifest DIRECTORY` to verify archived earlier 20-entry manifests and guest DLL hashes.", "",
        "With the fourth release receipts available, this command verifies their full-file hashes and builds the same compact snapshot from all 294 observations. It checks guest identities and the adapter identities for each qualified method. To regenerate the map in another directory, replace `--check` with `--output path/to/entry-scope.md`. The raw files contain process diagnostics and timing details that the snapshot omits.", "",
        "```sh",
        "python tests/WindEngine.Mod.Smoke/CoreClrOracle/entry-scope.py --check --receipt win-x64=artifacts/mod-conformance-fourth/native-coreclr-contracts/win-x64/cases.jsonl --receipt win-x86=artifacts/mod-conformance-fourth/native-coreclr-contracts/win-x86/cases.jsonl --receipt browser-wasm=artifacts/mod-conformance-fourth/browser-coreclr-contracts/cases.jsonl",
        "```", "",
    ])
    return "\n".join(out)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, help="Validate against the pinned upstream source tree")
    parser.add_argument("--verify-upstream", action="store_true", help="Check pinned upstream Git blobs, fetching missing sources")
    parser.add_argument("--player-manifest", type=Path, action="append", default=[])
    parser.add_argument("--receipt", action="append", default=[], metavar="RID=JSONL")
    parser.add_argument("--output", type=Path, default=HERE / "entry-scope.md")
    actions = parser.add_mutually_exclusive_group()
    actions.add_argument("--check", action="store_true")
    actions.add_argument("--list", action="store_true")
    actions.add_argument("--refresh-snapshot", action="store_true", help="Rebuild from pinned upstream sources and all three frozen receipt files")
    args = parser.parse_args()
    hashes = read_json(HERE.parent / "CoreClrContracts/aggregate.json")["guestSha256"]
    source = args.source or CACHE / "archives" / f"leanclr-{REVISION}"
    if args.refresh_snapshot:
        selected = entries(source)
        receipts = read_receipts(args.receipt, selected, hashes)
        SNAPSHOT.write_text(build_snapshot(selected, receipts, hashes), encoding="utf-8")
    selected, observations, metadata = load_snapshot(hashes)
    if args.source or args.verify_upstream:
        if list(selected.items()) != list(entries(source).items()):
            raise ValueError("Checked-in entry IDs or source lines differ from the official gate")
    if args.receipt and not args.refresh_snapshot:
        receipts = read_receipts(args.receipt, selected, hashes)
        for rid, (path, records, image) in receipts.items():
            digest = hashlib.sha256(path.read_bytes()).hexdigest().upper()
            if (image, digest) != (metadata["image." + rid], metadata["receipt." + rid]):
                raise ValueError(f"Supplied receipt differs from the recorded {rid} release")
            if any(observations[key][rid] != record["status"] for key, record in records.items()):
                raise ValueError(f"Supplied {rid} outcomes differ from the snapshot")
        if len(receipts) == len(RIDS) and build_snapshot(selected, receipts, hashes) != SNAPSHOT.read_text(encoding="utf-8"):
            raise ValueError("Checked-in snapshot differs from raw receipts")
    if args.list:
        print("suite\tid\tsha256")
        for key, (suite, _, _) in selected.items():
            print(f"{suite}\t{key}\t{hashes[suite]}")
        return
    output = report(selected, args.player_manifest, observations, metadata)
    if args.check:
        if args.output.read_text(encoding="utf-8") != output:
            sys.exit(f"Different coverage map: {args.output}")
    else:
        args.output.write_text(output, encoding="utf-8")
    print(f"Checked {len(selected)} ordered upstream selectors: {args.output}")


if __name__ == "__main__":
    main()
