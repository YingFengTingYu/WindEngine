#!/usr/bin/env python3
"""Build and sign a single-scene WindEngine visionOS application."""
import argparse
import json
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import tempfile

FRAMEWORKS = ['UIKit', 'CoreGraphics', 'QuartzCore', 'Metal', 'MetalKit', 'AVFoundation', 'AudioToolbox', 'GameController',
              'UniformTypeIdentifiers', 'UserNotifications']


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
    if not args.sdk_resources and (args.assembly.parent / 'licenses').is_dir():
        shutil.copytree(args.assembly.parent / 'licenses', destination, dirs_exist_ok=True)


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
    parser.add_argument('assembly', type=Path)
    parser.add_argument('--dependencies', type=Path, required=True)
    parser.add_argument('--sdk-resources', action='store_true')
    parser.add_argument('--minimum')
    parser.add_argument('--runtime', type=Path)
    parser.add_argument('--rid', choices=['visionos-arm64', 'visionossimulator-arm64'], required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--id')
    parser.add_argument('--title')
    parser.add_argument('--icons', type=Path)
    parser.add_argument('--icon-name')
    parser.add_argument('--version')
    parser.add_argument('--build')
    parser.add_argument('--info', type=Path)
    parser.add_argument('--asset', nargs=2, action='append', default=[])
    parser.add_argument('--sign', default='-')
    parser.add_argument('--profile', type=Path)
    parser.add_argument('--entitlements', type=Path)
    parser.add_argument('--localized-info', type=Path, action='append', default=[])
    args = parser.parse_args()
    if args.sdk_resources:
        if not args.minimum:
            parser.error('Specify --minimum for workload resources.')
        return sdk_resources(args)
    if not args.runtime or not args.id:
        parser.error('Standalone packaging requires --runtime and --id.')
    device = args.rid == 'visionos-arm64'
    if not re.fullmatch(r'[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+', args.id):
        parser.error('Invalid ApplicationId.')
    if not device and (args.sign != '-' or args.profile or args.entitlements):
        parser.error('Device signing options cannot be used for a simulator.')
    if device and (args.sign != '-' or args.profile or args.entitlements) and not (
            args.sign != '-' and args.profile and args.entitlements):
        parser.error('Device signing requires identity, profile and entitlements together.')
    executable = args.assembly.stem
    args.output.mkdir(parents=True, exist_ok=True)
    native = Path(__file__).resolve().parent
    binary = args.output / executable
    command = [sys.executable, args.runtime / 'ports/apple/publish.py', args.assembly,
               '--rid', args.rid, '--output', binary]
    speech = native / 'legacy_speech.m'
    for source in [speech, *sorted(native.glob('wind_*.m'))]:
        command.extend(['--source', source])
    for framework in FRAMEWORKS:
        command.extend(['--framework', framework])
    run(*command)
    build = subprocess.check_output(['xcrun', 'vtool', '-show-build', binary], text=True)
    minimum = re.findall(r'\bminos\s+(\d+(?:\.\d+)+)', build)
    if len(minimum) != 1:
        raise ValueError(f'Expected a single Mach-O deployment target in {binary}')

    info = plistlib.loads(args.info.read_bytes()) if args.info else {}
    info.update({
        'CFBundleExecutable': executable,
        'CFBundleIdentifier': args.id,
        'CFBundleDisplayName': args.title or executable,
        'CFBundleName': executable,
        'CFBundlePackageType': 'APPL',
        'CFBundleInfoDictionaryVersion': '6.0',
        'CFBundleShortVersionString': args.version or '1.0',
        'CFBundleVersion': args.build or '1',
        'CFBundleSupportedPlatforms': ['XROS' if device else 'XRSimulator'],
        'MinimumOSVersion': minimum[0],
        'UIDeviceFamily': [7],
        'UIApplicationSceneManifest': {
            'UIApplicationSupportsMultipleScenes': False,
            'UISceneConfigurations': {'UIWindowSceneSessionRoleApplication': [
                {'UISceneConfigurationName': 'WindEngine', 'UISceneDelegateClassName': 'WindScene'}
            ]},
        },
    })
    with tempfile.TemporaryDirectory(dir=args.output) as tmp:
        bundle = Path(tmp) / (executable + '.app')
        bundle.mkdir()
        for strings in args.localized_info:
            destination = bundle / strings.parent.name / 'InfoPlist.strings'
            destination.parent.mkdir(exist_ok=True)
            if destination.exists():
                parser.error(f'Duplicate localized InfoPlist: {destination}')
            shutil.copyfile(strings, destination)
        if args.icons:
            info.update(compile_icons(args, bundle, Path(tmp) / 'icons.plist', minimum[0]))
        (bundle / 'Info.plist').write_bytes(plistlib.dumps(info))
        shutil.copy2(binary, bundle / executable)
        assets = bundle / 'wind-assets'
        assets.mkdir()
        for source, target in args.asset:
            path = bundle / target.replace('\\', '/')
            if path.parent != assets or path.name in ('', '.', '..') or path.exists():
                parser.error(f'Invalid or duplicate resource: {target}')
            shutil.copy2(source, path)
        copy_notices(args, bundle / 'licenses')
        for name in ['LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT']:
            shutil.copy2(args.runtime / name, bundle / 'licenses' / ('dotnet-runtime-' + name))
        signing = ['codesign', '--force', '--sign', args.sign]
        if args.profile:
            shutil.copy2(args.profile, bundle / 'embedded.mobileprovision')
            signing += ['--entitlements', args.entitlements]
        run(*signing, bundle)
        run('codesign', '--verify', '--strict', bundle)
        destination = args.output / bundle.name
        if destination.exists():
            destination.rename(Path(tmp) / 'previous.app')
        bundle.rename(destination)
        print(destination)


if __name__ == '__main__':
    main()
