#!/usr/bin/env python3
"""Collect WindEngine notices and compile icons before the workload signs the bundle."""
import argparse
import json
from pathlib import Path
import plistlib
import shutil
import subprocess

def run(*args):
    subprocess.run([str(arg) for arg in args], check=True)


def copy_notices(args, destination):
    destination.mkdir()

    # A project reference exposes the source manifest, a NuGet reference ships its own notices.
    assets = json.loads(args.dependencies.read_text(encoding='utf-8-sig'))
    for key, entry in assets['libraries'].items():
        name = key.split('/')[0]
        if name != 'WindEngine' and not name.startswith('WindEngine.'):
            continue
        if entry['type'] == 'package':
            for folder in assets['packageFolders']:
                notices = Path(folder) / entry['path'] / 'licenses'
                if notices.is_dir():
                    shutil.copytree(notices, destination, dirs_exist_ok=True)
                    break
        elif entry['type'] == 'project':
            # Relative project paths are based on the executable project, not its output.
            project = (Path(assets['project']['restore']['projectPath']).parent / entry['path']).resolve()
            manifest = next((d / 'licenses/packages.json' for d in project.parents
                             if (d / 'licenses/packages.json').is_file()), None)
            if not manifest:
                continue
            data = json.loads(manifest.read_text())
            for component in data['packages'].get(name, {}).get('components', []):
                for notice in data['components'][component]:
                    target = destination / component
                    target.mkdir(exist_ok=True)
                    shutil.copy2(manifest.parents[1] / notice['file'], target)


def compile_icons(args, resources, partial, minimum):
    platform = 'xros' if args.rid == 'visionos-arm64' else 'xrsimulator'
    run('xcrun', '--sdk', platform, 'actool', '--compile', resources, '--platform', platform,
        '--target-device', 'vision', '--output-format', 'human-readable-text',
        '--minimum-deployment-target', minimum,
        '--app-icon', args.icon_name, '--output-partial-info-plist', partial, args.icons)
    if not (resources / 'Assets.car').is_file():
        raise ValueError('actool did not produce Assets.car.')
    return plistlib.loads(partial.read_bytes())


def sdk_resources(args):
    # The SDK owns the bundle, runtime notices, NativeAOT link and signing.
    resources = args.output / 'resources'
    resources.mkdir(parents=True)
    copy_notices(args, resources / 'licenses')
    info = plistlib.loads(args.info.read_bytes()) if args.info else {}
    if args.icons:
        info.update(compile_icons(args, resources, args.output / 'icons.plist', args.minimum))
    (args.output / 'Info.plist').write_bytes(plistlib.dumps(info))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dependencies', type=Path, required=True)
    parser.add_argument('--minimum', required=True)
    parser.add_argument('--rid', choices=['visionos-arm64', 'visionossimulator-arm64'], required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--icons', type=Path)
    parser.add_argument('--icon-name')
    parser.add_argument('--info', type=Path)
    sdk_resources(parser.parse_args())


if __name__ == '__main__':
    main()
