"""Prepare isolated .NET workloads or WP7 references for a Windows release job."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import zipfile


def download(url, sha256, destination):
    if not destination.exists():
        subprocess.run(["curl.exe", "--fail", "--silent", "--show-error", "--location",
                        "--retry", "3", "--output", destination, url], check=True)
    with destination.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != sha256:
            raise ValueError(f"SHA-256 mismatch for {destination.name}")


def install_workload(name, url, checksum, root):
    archive = root / (name + ".zip")
    download(url, checksum, archive)
    with zipfile.ZipFile(archive) as bundle:
        manifest, = [p for p in bundle.namelist() if p.endswith("/WorkloadManifest.json")]
        data = json.loads(bundle.read(manifest).decode("utf-8-sig"))
        sdk, = [(key, pack["version"]) for key, pack in data["packs"].items() if pack["kind"] == "sdk"]
        filename = ".".join((*sdk, "nupkg"))
        member, = [p for p in bundle.namelist() if p.endswith("/" + filename)]
        folder = root / "sdk-manifests" / "11.0.100" / ("nativeaot." + name) / data["version"]
        folder.mkdir(parents=True)
        for ext in ("json", "targets"):
            (folder / ("WorkloadManifest." + ext)).write_bytes(bundle.read(manifest.removesuffix("json") + ext))
        with zipfile.ZipFile(bundle.extract(member, root / name)) as pack:
            pack.extractall(root.joinpath("packs", *sdk))
        if name == "vita":
            # The SDK imports its targets and CoreLib from the outer distribution.
            bundle.extractall(root.joinpath("packs", *sdk, "Vita"))
        print(f"Installed {filename}")


def prepare_workloads(root, env, lock):
    switch = lock["switch"]
    vision = lock["visionOS"]
    apple = vision["repository"].removesuffix(".git")
    install_workload("libnx", switch["workload"], switch["sha256"], root)
    install_workload("visionos.macios", f"{apple}/releases/download/{vision['tag']}/{vision['archive']}",
                     vision["archiveSha256"], root)
    for key in ("ioslegacy", "openorbis", "vita"):
        entry = lock["releaseSdk"][key]
        install_workload(key, entry["url"], entry["sha256"], root)
    print(f"DOTNETSDK_WORKLOAD_MANIFEST_ROOTS={root / 'sdk-manifests'}", file=env)
    print(f"DOTNETSDK_WORKLOAD_PACK_ROOTS={root}", file=env)


def prepare_phone(root, env, lock):
    # Use reference assemblies only. Never install or redistribute the archived SDK.
    entry = lock["releaseSdk"]["wp71"]
    iso = root / "phone.iso"
    download(entry["url"], entry["sha256"], iso)
    tool = Path(os.environ["ProgramFiles"]) / "7-Zip" / "7z.exe"

    def extract(*args):
        subprocess.run([tool, "e", "-y", f"-o{root}", *args], check=True)

    extract("-tUdf", iso, r"WCU\WindowsPhone\WPSDK_en.cab", r"WCU\WindowsPhone\WindowsPhoneExtensions.msi")
    extract(root / "WPSDK_en.cab", "FL_WP.Phone.dll.*", "FL_SL.RefAsm.System.Windows.dll.*",
            "FL_NetCF.mscorlib.dll.*", "FL_NetCF.System.dll.*", "FL_NetCF.System.Core.dll.*",
            "FL_NetCF.System.Net.dll.*", "FL_NetCF.System.Xml.dll.*", "FL_NetCF.System.Xml.Linq.dll.*")
    extract(root / "WindowsPhoneExtensions.msi", "Wm7Microsoft_Xna_*_Refresh1_dll_File")
    refs = root / "refs"
    refs.mkdir()
    for path in root.glob("FL_*"):
        name = path.name.split(".dll.")[0].split(".", 1)[1].removeprefix("RefAsm.")
        if name == "Phone":
            name = "Microsoft.Phone"
        path.rename(refs / (name + ".dll"))
    for path in root.glob("Wm7*_Refresh1_dll_File"):
        name = path.name[3:].removesuffix("_Refresh1_dll_File").replace("_", ".")
        path.rename(refs / (name + ".dll"))
    print(f"WP71ReferenceAssemblies={refs}", file=env)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("group", choices=["community", "phone"])
    args = parser.parse_args()
    metadata = Path(__file__).resolve().parents[1] / "provenance" / "platform-toolchains.json"
    lock = json.loads(metadata.read_text(encoding="utf-8"))
    root = Path(os.environ["RUNNER_TEMP"]) / "wind-sdk"
    root.mkdir(exist_ok=True)
    prepare = prepare_phone if args.group == "phone" else prepare_workloads
    with open(os.environ["GITHUB_ENV"], "a", encoding="utf-8") as env:
        prepare(root, env, lock)
