"""Run original CoreCLR fixture methods as ordinary score mods in an existing NativeAOT player."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import tempfile
import time
from collections import Counter


def digest(path):
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest().upper()


def verify_player(path, rid):
    data = path.read_bytes()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    machine = struct.unpack_from("<H", data, pe + 4)[0]
    magic = struct.unpack_from("<H", data, pe + 24)[0]
    expected = {"win-x64": (0x8664, 0x20B), "win-x86": (0x14C, 0x10B)}[rid]
    if data[pe:pe+4] != b"PE\0\0" or (machine, magic) != expected:
        raise ValueError(f"Unexpected PE architecture for {rid}: {machine:#x}, {magic:#x}")
    table = pe + 24 + (112 if magic == 0x20B else 96)
    if struct.unpack_from("<II", data, table + 14 * 8) != (0, 0):
        raise ValueError("Expected a native executable without a CLR header.")
    return hex(machine)


def verify_scope(rows, tsv):
    with tsv.open(encoding="utf-8-sig", newline="") as file:
        scope = {row["id"]: (row["suite"], row["sha256"]) for row in csv.DictReader(file, delimiter="\t")}
    targets = {row["name"]: (row["suite"], row["sha256"]) for row in rows}
    if len(rows) != 98 or len(scope) != 98 or targets != scope:
        raise ValueError("The generated adapter inventory differs from the upstream selector.")


def run_player(exe):
    started = time.perf_counter()
    try:
        p = subprocess.run([str(exe)], cwd=exe.parent, capture_output=True, timeout=20,
                           creationflags=subprocess.CREATE_NO_WINDOW)
        code, stdout, stderr = p.returncode, p.stdout, p.stderr
    except subprocess.TimeoutExpired as exc:
        code, stdout, stderr = None, exc.stdout or b"", exc.stderr or b""
    return code, stdout.decode("utf-8", "replace"), stderr.decode("utf-8", "replace"), round(time.perf_counter() - started, 3)


def classify(case, code, stdout, stderr):
    values = dict((key, int(value)) for key, value in re.findall(
        r"^(Game|\+ Lua|\+ JavaScript|\+ C# and Math\.NET|\+ VB|\+ F#|Reload Lua|Unload JavaScript|Unload all)\s+(-?\d+)\s*$",
        stdout, re.MULTILINE))
    milestone = "launch"
    if values.get("+ JavaScript") == 28:
        milestone = "before-score-callback-receipt"
    if values.get("+ C# and Math.NET") == case["marker"]:
        milestone = "upstream-returned"
    if code == 0 and milestone == "upstream-returned" and values.get("+ VB") == case["repeat"] + 4 and values.get("Unload all") == 11:
        return "passed", "player-completed", "", values
    causes = [line.strip() for line in stderr.splitlines() if "Exception:" in line or "Exception :" in line]
    diagnostic = "\n".join(causes) or stderr.strip() or f"Expected score {case['marker']}, repeat+VB {case['repeat'] + 4} and unload score 11; got {values}"
    if code is None:
        return "timeout", milestone, diagnostic, values
    if milestone != "before-score-callback-receipt":
        return "host-failed", milestone, diagnostic, values
    if re.search(r"instruction budget|execution budget|execution limit|execution deadline|wall.clock|time limit", diagnostic, re.I):
        return "execution-limit", milestone, diagnostic, values
    if re.search(r"unavailable framework call.*(?:System\.GC::|System\.Environment::GetCommandLineArgs)|explicit garbage collection is disabled|not registered.*native|unregistered.*(?:native|runtime) import|requires.*(?:permission|grant)", diagnostic, re.I):
        return "profile-denied", milestone, diagnostic, values
    if (re.search(r"assert(?:ion)? (?:failed|failure)|: Assert\b|: Expected\b", diagnostic, re.I)
            or causes and re.search(r"^---> System\.InvalidOperationException: .+ failed\.?$", causes[-1], re.I)):
        return "assertion-failed", milestone, diagnostic, values
    return "vm-failed", milestone, diagnostic, values


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--player", type=Path, required=True)
    parser.add_argument("--rid", choices=("win-x64", "win-x86"), required=True)
    parser.add_argument("--prepared", type=Path, required=True)
    parser.add_argument("--scope", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--filter", default="")
    args = parser.parse_args()
    player, prepared, out = args.player.resolve(), args.prepared.resolve(), args.output.resolve()
    if os.name != "nt" or out.is_relative_to(player) or player.is_relative_to(out):
        raise ValueError("Use a separate output directory on Windows.")
    rows = json.loads((prepared / "manifest.json").read_text(encoding="utf-8"))
    verify_scope(rows, args.scope)
    cases = [c for c in rows if args.filter.lower() in c["name"].lower()]
    if not cases:
        raise ValueError("Filter did not match an upstream method.")
    out.mkdir(parents=True, exist_ok=True)
    if (out / "cases.jsonl").exists():
        raise FileExistsError("This output already has a run. Choose a new directory to preserve the first observation.")
    logs = out / "logs"
    logs.mkdir(exist_ok=True)
    exe = Path("Hello.Mod.exe")
    slot = Path("mods/CSharpAwards")
    adapter_slot, original_slot = slot / "CSharpAwards.dll", slot / "MathNet.Numerics.dll"
    essentials = [exe, Path("mods/bonus.lua"), Path("mods/double.js"), Path("mods/VisualBasicAwards/VisualBasicAwards.dll"),
                  Path("mods/FSharpAwards/FSharpAwards.dll")]
    originals = {path.as_posix(): digest(player / path) for path in [*essentials, original_slot, adapter_slot]}
    machine = verify_player(player / exe, args.rid)
    shutil.copyfile(args.scope, out / "scope.tsv")
    counts = Counter()
    with tempfile.TemporaryDirectory(prefix="replica-", dir=out) as temp, (out / "cases.jsonl").open("x", encoding="utf-8") as report:
        replica = Path(temp)
        for path in essentials:
            (replica / path).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(player / path, replica / path)
            if digest(replica / path) != originals[path.as_posix()]:
                raise ValueError(f"Replica copy changed: {path}")
        (replica / slot).mkdir()
        for i, case in enumerate(cases, 1):
            for target, source, sha in [(adapter_slot, case["adapter"], case["adapterSha256"]),
                                        (original_slot, case["originalFile"], case["sha256"])]:
                shutil.copyfile(prepared / source, replica / target)
                if digest(replica / target) != sha:
                    raise ValueError(f"Unexpected physical slot bytes: {target}")
            code, stdout, stderr, seconds = run_player(replica / exe)
            status, milestone, diagnostic, scores = classify(case, code, stdout, stderr)
            log = f"logs/{case['suite']}-{case['method']}.log"
            (out / log).write_bytes(f"stdout:\n{stdout}\nstderr:\n{stderr}".encode("utf-8"))
            record = {**case, "runtimeIdentifier": args.rid, "playerSha256": originals[exe.as_posix()],
                      "status": status, "exitCode": code, "milestone": milestone, "diagnostic": diagnostic,
                      "scores": scores, "seconds": seconds, "log": log}
            report.write(json.dumps(record, ensure_ascii=False) + "\n")
            report.flush()
            counts[status] += 1
            if status != "passed" or i % 20 == 0:
                print(f"{args.rid} {i}/{len(cases)} {status}: {case['name']}", flush=True)
    if any(digest(player / path) != sha for path, sha in originals.items()):
        raise ValueError("Original published input changed during replay.")
    summary = {"runtimeIdentifier": args.rid, "playerDirectory": str(player), "playerSha256": originals[exe.as_posix()],
               "peMachine": machine, "clrHeaderRva": 0, "args": [], "scope": "fixed upstream aot-contracts.py selectors",
               "profile": "ordinary score.award.v1; default DotNetModBackend", "filter": args.filter,
               "count": len(cases), "statuses": counts, "unchangedSourceFiles": originals, "manifestSha256": digest(prepared / "manifest.json")}
    (out / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary["statuses"]), flush=True)
    if not counts["passed"] and not args.filter:
        raise RuntimeError("No original selector produced a verified positive receipt.")


if __name__ == "__main__":
    main()
