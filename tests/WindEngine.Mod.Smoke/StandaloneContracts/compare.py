"""Execute each upstream assertion in a fresh process and persist every outcome."""
import argparse
import hashlib
import json
import subprocess
from collections import Counter
from pathlib import Path


def observe(command):
    try:
        run = subprocess.run([str(value) for value in command], capture_output=True,
                             encoding="utf-8", errors="replace", timeout=30)
    except subprocess.TimeoutExpired:
        return {"outcome": "timeout", "detail": "30 seconds"}
    message = (run.stdout + "\n" + run.stderr).strip()
    return {"outcome": "passed" if run.returncode == 0 else "failed",
            "exit": run.returncode, "detail": "" if run.returncode == 0 else message[:4000]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("cache", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--filter", default="")
    parser.add_argument("--dotnet", default="dotnet", help="Host executable for the CLR and Wind VM observations")
    parser.add_argument("--extended-budget", action="store_true")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--leanrun", type=Path)
    parser.add_argument("--bcl", type=Path)
    config = parser.parse_args()
    runner = config.cache / "runner" / "WindRunner.dll"
    results = []
    with (config.output / "cases.jsonl").open("w", encoding="utf-8") as report:
        for directory in sorted((config.cache / "guests").iterdir()):
            suite = directory.name
            image = directory / (suite + ".dll")
            digest = hashlib.sha256(image.read_bytes()).hexdigest().upper()
            # Each original Main takes a method name and dispatches this exact selector shape.
            names = subprocess.check_output([config.dotnet, runner, "--selectors", image, suite + ".Program"],
                                            text=True, encoding="utf-8").splitlines()
            if not names or len(set(names)) != len(names):
                raise ValueError(f"Empty or ambiguous inventory in {suite}")
            for name in names:
                if name == "All" or config.filter.casefold() not in (suite + "." + name).casefold():
                    continue
                row = {"suite": suite, "method": name, "sha256": digest}
                arguments = [runner, image, suite + ".Program", name]
                # FailureCleanup checks LeanCLR's stronger transactional overwrite guarantee.
                # The stock marshaller need not preserve allocated fields following an error.
                row["clr"] = ({"outcome": "excluded", "detail": "LeanCLR-only failed-write ownership contract"}
                              if suite == "StructMarshalTests" and name == "FailureCleanup"
                              else observe([config.dotnet, image, name]))
                row["wind"] = observe([config.dotnet, *arguments, "default"])
                row["windGc"] = observe([config.dotnet, *arguments, "gc"])
                if config.extended_budget:
                    row["windGcExtended"] = observe([config.dotnet, *arguments, "gc-extended"])
                if config.leanrun:
                    row["leanclr"] = observe([config.leanrun, "-l", image.parent, "-l", config.bcl,
                                             "-e", suite + ".Program::" + name, suite])
                report.write(json.dumps(row, ensure_ascii=False) + "\n")
                report.flush()
                results.append(row)
    if not results:
        raise ValueError("The filter matched no upstream selectors.")
    targets = ["clr", "wind", "windGc"] + (["windGcExtended"] if config.extended_budget else []) + (["leanclr"] if config.leanrun else [])
    counts = {}
    for suite in sorted({row["suite"] for row in results}):
        rows = [row for row in results if row["suite"] == suite]
        counts[suite] = {target: dict(Counter(row[target]["outcome"] for row in rows)) for target in targets}
    totals = {target: dict(Counter(row[target]["outcome"] for row in results)) for target in targets}
    summary = {"selectors": len(results), "suites": counts, "totals": totals, "executionHost": config.dotnet,
               "windSha256": hashlib.sha256((runner.parent / "WindEngine.Mod.DotNet.dll").read_bytes()).hexdigest().upper(),
               "sdk": subprocess.check_output(["dotnet", "--version"], text=True).strip()}
    if config.leanrun:
        summary["leanrunSha256"] = hashlib.sha256(config.leanrun.read_bytes()).hexdigest().upper()
    (config.output / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))
    if config.check:
        mismatches = []
        expected_counts = {"ReflectionInvokeTests": 8, "ReflectionMetadataTests": 15, "StructMarshalTests": 24}
        if "RuntimeTypeContracts" in counts:
            expected_counts["RuntimeTypeContracts"] = 3
        if not config.filter and {suite: sum(info["wind"].values()) for suite, info in counts.items()} != expected_counts:
            mismatches.append("The pinned selector inventory changed.")
        for row in results:
            passed_profile = row["windGcExtended"] if config.extended_budget else row["windGc"]
            expected_clr = "excluded" if row["suite"] == "StructMarshalTests" and row["method"] == "FailureCleanup" else "passed"
            if (passed_profile["outcome"] != "passed" or row["clr"]["outcome"] != expected_clr
                    or config.leanrun and row["leanclr"]["outcome"] != "passed"):
                mismatches.append(f"{row['suite']}.{row['method']}")
        if mismatches:
            raise RuntimeError("Baseline differences: " + ", ".join(mismatches))


if __name__ == "__main__":
    main()
