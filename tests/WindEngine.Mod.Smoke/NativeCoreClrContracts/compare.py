"""Compare returned assertions, guest identity and bootstrapping adapter across player hosts."""
import argparse
from collections import Counter
import json
from pathlib import Path


def records(directory):
    rows = [json.loads(line) for line in (directory / "cases.jsonl").read_text(encoding="utf-8").splitlines()]
    by_name = {row["name"]: row for row in rows}
    if len(rows) != 98 or len(by_name) != len(rows):
        raise ValueError(f"Incomplete receipt set: {directory}")
    return by_name


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("native", type=Path)
    parser.add_argument("browser", type=Path)
    args = parser.parse_args()
    web = records(args.browser)
    x64, x86 = [records(args.native / arch) for arch in ("win-x64", "win-x86")]
    if web.keys() != x64.keys() or x64.keys() != x86.keys():
        raise ValueError("Canonical upstream selectors differ across hosts.")
    counts = {"win-x64": Counter(), "win-x86": Counter(), "chromium": Counter()}
    different = []
    for name, browser in web.items():
        a, b = x64[name], x86[name]
        if (a["sha256"] != browser["sha256"] or a["sha256"] != b["sha256"]
                or a["sourceAdapterSha256"] != browser["adapterSha256"] or a["sourceAdapterSha256"] != b["sourceAdapterSha256"]
                or a["adapterSha256"] != b["adapterSha256"]):
            raise ValueError(f"Guest or adapter bytes differ across host runs: {name}")
        result = [row["status"] == "passed" for row in (a, b, browser)]
        if len(set(result)) != 1:
            different.append({"name": name, "win-x64": a["status"], "win-x86": b["status"], "chromium": browser["status"]})
        for platform, row in zip(counts, (a, b, browser)):
            counts[platform][row["status"]] += 1
    print(json.dumps({"checked": len(web), "statuses": counts, "differentReturnOutcomes": different}, indent=2))
    if different:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
