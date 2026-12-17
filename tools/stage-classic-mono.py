#!/usr/bin/env python3
"""Stage the built netstandard2.1 runtime libraries for classic Mono."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree

root = Path(__file__).resolve().parents[1]
tfm = "netstandard2.1"
host_prefix = "WindEngine.Platforms."
host_base = root / "src/platforms"
host_projects = {
    name: project
    for name in ("Linux", "FreeBSD", "Haiku", "OpenBSD", "NetBSD")
    if (project := host_base / f"{host_prefix}{name}" / f"{host_prefix}{name}.csproj").is_file()
}
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("destination", type=Path, help="Mono application directory (managed dependencies will be refreshed)")
parser.add_argument("--include-portable-libraries", action="store_true",
                    help="also stage the optional multi-target runtime libraries (no platform hosts)")
parser.add_argument("--platform", choices=tuple(host_projects),
                    help="stage the chosen native desktop backend plus its managed graphics libraries")
parser.add_argument("--configuration", default="Release")
parser.add_argument("--dotnet", default="dotnet")
args = parser.parse_args()

core = root / "src/WindEngine/WindEngine.csproj"
gl = root / "src/graphics/WindEngine.Graphics.OpenGL/WindEngine.Graphics.OpenGL.csproj"
projects = [core, gl]
if args.include_portable_libraries:
    names = (root / "build/multi-target-packages.txt").read_text(encoding="utf-8").splitlines()
    for name in names:
        if name and name not in {project.stem for project in projects}:
            projects.append(next((root / "src").rglob(f"{name}.csproj")))
if args.platform:
    host = host_projects[args.platform]
    for reference in ElementTree.parse(host).iter("ProjectReference"):
        include = reference.get("Include")
        if not include:
            continue
        project = (host.parent / include.replace(chr(92), "/")).resolve()
        if project.stem.startswith("WindEngine.Graphics.") and project not in projects:
            projects.append(project)
    projects.append(host)

for project in projects[1:]:  # OpenGL also builds Core.
    subprocess.run([args.dotnet, "build", str(project), "-f", tfm, "-c", args.configuration, "-m:1"],
                   cwd=root, check=True)
destination = args.destination.resolve()

versions = {}
for project in projects:
    for ref in ElementTree.parse(project).iter("PackageReference"):
        if "Include" in ref.attrib and "Version" in ref.attrib:
            versions[ref.attrib["Include"]] = ref.attrib["Version"]
fallback_roots = ["Markdig", "System.Text.Json"]
fallback_assets = {"Markdig.dll", "Microsoft.Bcl.AsyncInterfaces.dll"}
if args.include_portable_libraries:
    fallback_roots.append("Jint")
    fallback_assets.update(("Jint.dll", "Acornima.dll"))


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
    portable = [path for project in projects for path in assets(project.parent / "obj/project.assets.json", tfm)]
    fallback = assets(work / "obj/project.assets.json", "netstandard2.0")
    preferred = {p.name: p for p in portable}
    for p in fallback:
        if p.name in fallback_assets or p.name not in preferred:
            preferred[p.name] = p
    for project in projects:
        name = f"{project.stem}.dll"
        preferred[name] = project.parent / "bin" / args.configuration / tfm / name
    if not all(path.is_file() for path in preferred.values()):
        raise FileNotFoundError("Incomplete portable output; nothing was staged.")
    destination.mkdir(parents=True, exist_ok=True)
    for name, path in preferred.items():
        shutil.copy2(path, destination / name)
    # A published archive already contains the application's complete asset set.
    # Only stage loose dependencies for build outputs and loose publishes.
    if not (destination / "Game.content").is_file():
        for project in projects:
            output = project.parent / "bin" / args.configuration / tfm / "wind-assets"
            if output.is_dir():
                shutil.copytree(output, destination / "wind-assets", dirs_exist_ok=True)
print(f"Staged {len(preferred)} managed assemblies for classic Mono in {destination}")
