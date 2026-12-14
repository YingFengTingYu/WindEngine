#!/usr/bin/env python3
"""Stage the built netstandard2.1 Core/OpenGL assemblies for classic Mono."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree

root = Path(__file__).resolve().parents[1]
tfm = "netstandard2.1"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("destination", type=Path, help="Mono application directory (managed dependencies will be refreshed)")
parser.add_argument("--configuration", default="Release")
parser.add_argument("--dotnet", default="dotnet")
args = parser.parse_args()

core = root / "src/WindEngine"
gl = root / "src/graphics/WindEngine.Graphics.OpenGL"
subprocess.run([args.dotnet, "build", str(gl), "-f", tfm, "-c", args.configuration, "-m:1"], cwd=root, check=True)
destination = args.destination.resolve()

core_project = ElementTree.parse(core / "WindEngine.csproj")
versions = {ref.attrib["Include"]: ref.attrib["Version"] for ref in core_project.iter("PackageReference")}
fallback_roots = ("Markdig", "System.Text.Json")
fallback_assets = {"Markdig.dll", "Microsoft.Bcl.AsyncInterfaces.dll"}


def assets(path, framework):
    data = json.loads(path.read_text(encoding="utf-8"))
    result = []
    for package, content in data["targets"][framework].items():
        library = data["libraries"][package]
        if library["type"] != "package":
            continue
        for relative in content.get("runtime", {}):
            if not relative.endswith(".dll"):
                continue
            full_path = next((Path(cache) / library["path"] / relative
                              for cache in data["packageFolders"]
                              if (Path(cache) / library["path"] / relative).is_file()), None)
            if full_path is None:
                raise FileNotFoundError(f"{package}: missing restored library {relative}")
            result.append(full_path)
    return result


# Classic Mono can have a ReadOnlySpan<T> metadata mismatch.
# The official Markdig 2.0 asset instead uses System.Memory's compatible API.
# Also restore the JSON 2.0 dependency graph: the JSON assembly references the
# concrete async interfaces and Tasks.Extensions that the 2.1 graph omits.
with tempfile.TemporaryDirectory(prefix="windengine-classic-mono-") as work:
    work = Path(work)
    project = work / "MonoHostAssets.csproj"
    project.write_text(
        f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup>'
        '<ItemGroup>' + ''.join(f'<PackageReference Include="{name}" Version="{versions[name]}" />'
                               for name in fallback_roots) + '</ItemGroup></Project>',
        encoding="utf-8",
    )
    subprocess.run([args.dotnet, "restore", str(project), "--configfile", str(root / "NuGet.Config")], cwd=work, check=True)
    portable = assets(gl / "obj/project.assets.json", tfm)
    fallback = assets(work / "obj/project.assets.json", "netstandard2.0")
    preferred = {p.name: p for p in portable}
    for p in fallback:
        if p.name in fallback_assets or p.name not in preferred:
            preferred[p.name] = p
    output = gl / "bin" / args.configuration / tfm
    for name in ("WindEngine.dll", "WindEngine.Graphics.OpenGL.dll"):
        preferred[name] = output / name
    if not all(path.is_file() for path in preferred.values()):
        raise FileNotFoundError("Incomplete portable output; nothing was staged.")
    destination.mkdir(parents=True, exist_ok=True)
    for name, path in preferred.items():
        shutil.copy2(path, destination / name)
    if (output / "wind-assets").is_dir():
        shutil.copytree(output / "wind-assets", destination / "wind-assets", dirs_exist_ok=True)
print(f"Staged {len(preferred)} managed assemblies for classic Mono in {destination}")
