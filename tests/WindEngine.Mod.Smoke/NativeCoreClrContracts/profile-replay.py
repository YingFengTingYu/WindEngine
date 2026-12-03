"""Replay the unchanged managed fixtures through an instrumented test player's default and isolated profiles."""
import argparse
import base64
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import tempfile

from replay import verify_player


def fingerprint(data):
    return hashlib.sha256(data).hexdigest().upper()


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def tsv(path):
    with path.open(encoding="utf-8-sig", newline="") as handle:
        return list(csv.DictReader(handle, delimiter="\t"))


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def read_adapter_execution(lines, adapter):
    if not lines or not lines[0].startswith("adapter-execution "):
        return lines, {}
    _, version, offset, image_hash = lines[0].split()
    offset = int(offset)
    version_bytes = struct.pack("<4H", *map(int, version.split(".")))
    if offset < 0 or adapter[offset:offset + 8] != bytes(8):
        raise ValueError("The execution receipt does not point at a zero-version AssemblyRef field.")
    expected = adapter[:offset] + version_bytes + adapter[offset + 8:]
    if fingerprint(expected) != image_hash:
        raise ValueError("The execution adapter differs outside the reported AssemblyRef version.")
    return lines[1:], {"executionAdapterSha256": image_hash, "modSdkAssemblyVersion": version, "adapterSdkVersionOffset": offset}


def check_host_guards(exe, runtime, data, directory):
    selector = "ManagedNet10.Smoke.Program::TestBasics"
    row, adapter, guest, common = data[selector]
    original = directory / "original.dll"
    original.write_bytes(adapter)
    changed = directory / "changed.dll"
    changed.write_bytes(adapter + b"\0")
    changed_hash = fingerprint(changed.read_bytes())
    cases = [
        ("self-reported adapter hash", changed, guest, common, changed_hash, row["sha256"], "default", "hash mismatch"),
        ("substituted original DLL", original, common, common, row["adapterSha256"], fingerprint(common.read_bytes()), "default", "hash mismatch"),
        ("substituted Common.dll", original, guest, guest, row["adapterSha256"], row["sha256"], "default", "hash mismatch"),
        ("unknown profile", original, guest, common, row["adapterSha256"], row["sha256"], "other", "Unknown upstream test profile"),
        ("setting outside the allowlist", original, guest, common, row["adapterSha256"], row["sha256"], "upstream-contracts", "No isolated setting"),
    ]
    records = []
    for label, callback, assembly, dependency, adapter_hash, guest_hash, profile, expected_message in cases:
        result = subprocess.run([exe, "--external-coreclr", profile, "Smoke", selector, callback, assembly, dependency,
                                 adapter_hash, guest_hash], timeout=30, capture_output=True, encoding="utf-8", errors="replace")
        rejected = result.returncode == 1 and result.stdout.strip() == runtime and expected_message in result.stderr
        records.append({"name": label, "rejectedAsExpected": rejected, "diagnostic": result.stderr.splitlines()[0] if result.stderr else ""})
    return records


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("player", type=Path)
    parser.add_argument("rid", choices=("win-x64", "win-x86"))
    parser.add_argument("shared", type=Path)
    parser.add_argument("scope", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--managed", action="store_true")
    parser.add_argument("--executable", choices=("Hello.Mod.exe", "Hello.Mod.Game.exe"))
    args = parser.parse_args()

    player = args.player.resolve()
    if args.executable:
        exe = player / args.executable
    else:
        exe = player / "Hello.Mod.exe"
        if not exe.is_file():
            exe = player / "Hello.Mod.Game.exe"
    if not exe.is_file():
        parser.error(f"Player executable not found: {exe}")
    machine = verify_player(exe, args.rid)

    scope = {row["id"]: row for row in tsv(args.scope)}
    pinned = {row["selector"]: row for row in tsv(Path(__file__).with_name("pinned-adapters.tsv"))}
    if len(scope) != 98 or scope.keys() != pinned.keys():
        raise ValueError("Callback pins and canonical upstream selectors differ.")
    data = {}
    for group in ("Smoke", "GcContracts", "ApiContracts", "ApiVarargs"):
        directory = args.shared.resolve() / group
        methods = read_json(directory / "methods.json")
        adapters = read_json(directory / "adapters.json")
        guest = directory / "CoreTests.dll"
        common = directory / "Common.dll"
        sha = fingerprint(guest.read_bytes())
        for row in methods:
            name = row["name"]
            adapter = base64.b64decode(adapters[name], validate=True)
            if (name in data or scope[name]["suite"] != row["suite"] or scope[name]["sha256"] != sha or row["sha256"] != sha
                    or row["adapterSha256"] != fingerprint(adapter) or pinned[name]["adapterSha256"] != row["adapterSha256"]):
                raise ValueError(f"External selector, original DLL or adapter changed: {name}")
            data[name] = (row, adapter, guest, common)
    if data.keys() != scope.keys():
        raise ValueError("External fixture set incomplete.")

    arch = args.rid.split("-")[1].upper()
    runtime = f"host {arch} dynamic={args.managed}"
    args.output.mkdir(parents=True, exist_ok=True)
    totals = {"default": Counter(), "upstream-contracts": Counter()}
    sdk_receipts = Counter()
    unexpected = []
    with (args.output / "cases.jsonl").open("x", encoding="utf-8") as journal, tempfile.TemporaryDirectory(dir=args.output) as stage:
        adapter_path = (Path(stage) / "Adapter.dll").resolve()
        for name in scope:
            row, adapter, guest, common = data[name]
            adapter_path.write_bytes(adapter)
            setting = pinned[name]["isolatedSetting"]
            for profile in (("default",) if setting == "-" else ("default", "upstream-contracts")):
                command = [exe, "--external-coreclr", profile, row["suite"], name, adapter_path, guest, common,
                           row["adapterSha256"], row["sha256"]]
                result = subprocess.run(command, capture_output=True, timeout=30, encoding="utf-8", errors="replace")
                lines = result.stdout.strip().splitlines()
                if not lines or lines[0] != runtime:
                    raise ValueError(f"Wrong player, bitness, or execution mode: expected {runtime}, received {lines!r}")
                outcome, binding = read_adapter_execution(lines[1:], adapter)
                if binding:
                    sdk_receipts[binding["modSdkAssemblyVersion"]] += 1
                passed = result.returncode == 0 and outcome == ["passed"] and not result.stderr.strip()
                recognized = (result.returncode == 0 and not result.stderr.strip() and len(outcome) == 2 and
                              outcome[0] == "expected-default:" + setting and bool(outcome[1]))
                diagnostic = outcome[1] if recognized else result.stderr.strip()
                expected_pass = profile != "default" or setting == "-"
                correct = passed if expected_pass else recognized
                if not correct:
                    unexpected.append({"selector": name, "profile": profile, "diagnostic": diagnostic, "stdout": lines})
                status = "passed" if passed else "failed"
                totals[profile][status] += 1
                observed = {**row, **binding, "profile": profile, "setting": setting if profile != "default" else None,
                            "status": status, "diagnostic": diagnostic or None, "expected": correct, "exitCode": result.returncode}
                journal.write(json.dumps(observed) + "\n")
                journal.flush()
        guards = check_host_guards(exe, runtime, data, Path(stage).resolve())
    if sum(totals["default"].values()) != 98 or sum(totals["upstream-contracts"].values()) != 18:
        raise ValueError("Incomplete default-versus-configured comparison.")
    summary = {"runtimeIdentifier": args.rid, "dynamicCode": args.managed, "player": str(exe), "machine": machine,
               "playerSha256": fingerprint(exe.read_bytes()), "counts": totals, "unexpected": unexpected,
               "hostGuards": guards, "adapterExecutionReceiptsBySdkVersion": sdk_receipts}
    if args.managed:
        summary["managedHostSha256"] = fingerprint(exe.with_suffix(".dll").read_bytes())
    write_json(args.output / "summary.json", summary)
    print(json.dumps(summary, ensure_ascii=False))
    if unexpected or not all(case["rejectedAsExpected"] for case in guards):
        raise SystemExit(1)


if __name__ == "__main__":
    main()
