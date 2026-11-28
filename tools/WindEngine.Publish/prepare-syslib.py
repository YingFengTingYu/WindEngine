"""Materialize the Linux target libraries used by pack-windows-aot.ps1 on Windows."""
import argparse
import gzip
import hashlib
import io
import json
import shutil
import subprocess
import tarfile
import tempfile
from pathlib import Path
from urllib.parse import urlsplit


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def download(url, checksum, cache):
    target = cache / checksum / Path(urlsplit(url).path).name
    target.parent.mkdir(parents=True, exist_ok=True)
    if target.is_file() and digest(target) == checksum:
        return target
    with tempfile.TemporaryDirectory(dir=target.parent) as work:
        partial = Path(work) / "download"
        subprocess.run(["curl.exe", "--fail", "--location", "--retry", "2", "--output", partial, url], check=True)
        if digest(partial) != checksum:
            raise ValueError(f"SHA-256 mismatch for {url}")
        partial.replace(target)
    return target


def extract_files(archive, mapping, output):
    pending = dict(mapping)
    with archive:
        for member in archive:
            name = member.name.removeprefix("./")
            if name not in pending:
                continue
            if not member.isfile():
                raise ValueError(f"Expected a regular file at {name}")
            target = output / pending.pop(name)
            target.parent.mkdir(parents=True, exist_ok=True)
            with archive.extractfile(member) as source, target.open("wb") as dest:
                shutil.copyfileobj(source, dest)
    if pending:
        raise ValueError(f"Missing archive members: {', '.join(pending)}")


def prepare(source, cache, output):
    package = download(source["url"], source["sha256"], cache)
    if package.suffix == ".deb":
        members = subprocess.check_output(["tar.exe", "tf", package], text=True).splitlines()
        data_name = next(name for name in members if name.startswith("data.tar."))
        data = subprocess.check_output(["tar.exe", "xOf", package, data_name])
        archive = tarfile.open(fileobj=io.BytesIO(data), mode="r|*")
    elif package.suffix == ".apk":
        # Alpine v2 packages contain concatenated signed tar+gzip members.
        with gzip.open(package, "rb") as stream:
            extract_files(tarfile.open(fileobj=stream, mode="r|", ignore_zeros=True), source["files"], output)
        return
    else:
        archive = tarfile.open(package, mode="r|*")
    extract_files(archive, source["files"], output)


def stage_restore_packs(rid, lock, cache, feed):
    source = lock["archives"].get(rid)
    if not source:
        return
    archive = download(source["url"], source["sha256"], cache)
    suffix = f"{rid}.{lock['runtimeVersion']}.nupkg"
    names = [f"{prefix}.{suffix}" for prefix in (
        "Microsoft.NETCore.App.Host", "Microsoft.NETCore.App.Runtime",
        "Microsoft.NETCore.App.Runtime.NativeAOT", "Microsoft.AspNetCore.App.Runtime")]
    feed.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=feed.parent) as work:
        staged = Path(work)
        extract_files(tarfile.open(archive, mode="r|gz"), {name: name for name in names}, staged)
        for name in names:
            target = feed / name
            if target.exists() and digest(target) != digest(staged / name):
                raise ValueError(f"Different package already exists at {target}")
            if not target.exists():
                (staged / name).replace(target)


def main():
    here = Path(__file__).resolve().parent
    sources = json.loads((here / "syslibs.json").read_text(encoding="utf-8"))
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", choices=sources)
    parser.add_argument("directory", type=Path, help="Toolchain staging root")
    parser.add_argument("--restore-feed", type=Path, help="Stage the original community NuGet packages used by the first dotnet restore")
    args = parser.parse_args()
    cache = args.directory / "downloads"
    if args.restore_feed:
        lock = json.loads((here / "toolchains.json").read_text(encoding="utf-8"))["communityRestore"]
        stage_restore_packs(args.target, lock, cache, args.restore_feed)
    output = args.directory / "syslib" / args.target
    for source in sources[args.target]:
        prepare(source, cache, output)
    texts = json.loads((here / "licenses.json").read_text(encoding="utf-8"))
    libc = "musl" if "-musl-" in args.target else "glibc"
    for name, entry in texts.items():
        if name.split("/")[0] not in ("gcc", libc):
            continue
        target = output / "licenses" / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(download(entry["url"], entry["sha256"], cache), target)
    print(output)


if __name__ == "__main__":
    main()
