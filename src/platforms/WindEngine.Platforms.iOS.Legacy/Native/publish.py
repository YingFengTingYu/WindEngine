#!/usr/bin/env python3
"""使用游戏项目的资源目录与 bundle，构建旧 iOS ARMv7/ARM64 应用。"""

import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile


def run(arguments):
    subprocess.run([str(value) for value in arguments], check=True)


def build(project, runtime, sdk, native, output, arch):
    output.mkdir(parents=True, exist_ok=True)
    triple = ('armv7' if arch == 'arm' else 'arm64') + '-apple-ios7.0'
    objects = []
    for name in ['legacy_host.m', 'legacy_gamepad.m', 'legacy_speech.m', 'legacy_files.m', 'legacy_preferences.m', 'legacy_http.m', 'legacy_trust.m', 'legacy_random.c']:
        destination = output / (Path(name).stem + '.o')
        flags = ['-fblocks'] if name.endswith('.m') else []
        if name.endswith('.m') and name != 'legacy_host.m':
            flags.append('-fobjc-arc')
        run([
            'xcrun', 'clang', '-target', triple, '-isysroot', sdk, '-fPIC', *flags,
            '-Werror=unguarded-availability', '-c', native / name, '-o', destination,
        ])
        objects.append(destination)
    crypto = runtime / 'src/native/libs/System.Security.Cryptography.Native.Apple'
    digest = output / 'pal_digest.o'
    run([
        'xcrun', 'clang', '-target', triple, '-isysroot', sdk, '-fPIC',
        '-I', runtime / 'src/native/libs/Common', '-include', 'stdlib.h', '-include', 'string.h',
        '-c', crypto / 'pal_digest.c', '-o', digest,
    ])
    objects.append(digest)
    command = [
        sys.executable, runtime / 'ports/ios-legacy/publish-project.py', project,
        '--arch', arch, '--sdk', sdk, '--output', output / 'code', '--strip', '--direct-pinvoke', '__Internal',
    ]
    for object_file in objects:
        command += ['--native-library', object_file]
    command += ['--direct-pinvoke', 'libSystem.Security.Cryptography.Native.Apple!AppleCryptoNative_GetRandomBytes']
    for entry in sorted(set(re.findall(r'\b(AppleCryptoNative_Digest\w+)\s*\(', (crypto / 'pal_digest.h').read_text()))):
        command += ['--direct-pinvoke', 'libSystem.Security.Cryptography.Native.Apple!' + entry]
    runtime_native = runtime / f'artifacts/obj/coreclr/ios.{arch}.Release/legacy-ios'
    compression = runtime_native / 'libs-native/System.IO.Compression.Native/libSystem.IO.Compression.Native.a'
    command += ['--native-library', compression, '--direct-pinvoke', 'libSystem.IO.Compression.Native']
    for archive in sorted((runtime_native / '_deps').rglob('*.a')):
        if archive.name in ['libbrotlicommon.a', 'libbrotlidec.a', 'libbrotlienc.a', 'libz.a', 'libzlibstatic.a']:
            command += ['--native-library', archive]
    for framework in [
        'UIKit', 'GLKit', 'OpenGLES', 'QuartzCore', 'CoreGraphics',
        'AudioToolbox', 'AVFoundation', 'GameController', 'CoreMotion', 'Security',
    ]:
        command += ['--link-framework', framework]
    run(command)
    publication = output / 'code/publish'
    manifest = json.loads((publication / 'build-manifest.json').read_text())
    binary = (publication / manifest['binary']).resolve()
    if not binary.is_relative_to(publication.resolve()) or not manifest['static_audit_passed']:
        raise ValueError('NativeAOT 发布审核失败或程序路径无效。')
    if hashlib.sha256(binary.read_bytes()).hexdigest() != manifest['sha256']:
        raise ValueError('NativeAOT 程序与发布清单的哈希不符。')
    return binary


def stage_app_icons(root, name, bundle, info):
    if not re.fullmatch(r'[a-zA-Z0-9_]+', name):
        raise ValueError('Invalid legacy app icon name.')
    for suffix in ['57', '57@2x', '60@2x', '60@3x', '72', '72@2x', '76', '76@2x', '83@2x']:
        filename = f'{name}_{suffix}.png'
        shutil.copy2(root / filename, bundle / filename)
    phone = [f'{name}_{size}' for size in [57, 60]]
    tablet = [f'{name}_{size}' for size in [57, 60, 72, 76, 83]]
    info['CFBundleIconFiles'] = phone
    for key, filenames in [('CFBundleIcons', phone), ('CFBundleIcons~ipad', tablet)]:
        primary = info.setdefault(key, {}).setdefault('CFBundlePrimaryIcon', {})
        primary['CFBundleIconFiles'] = filenames
        primary.pop('CFBundleIconName', None)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    parser.add_argument('--runtime', type=Path, required=True)
    parser.add_argument('--sdk', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--info', type=Path, required=True)
    parser.add_argument('--arch', choices=['universal', 'arm', 'arm64'], default='universal')
    parser.add_argument('--sign', default='-')
    parser.add_argument('--assets', type=Path)
    parser.add_argument('--app-icons', type=Path)
    parser.add_argument('--app-icon-name', default='app_icon')
    parser.add_argument('--asset', nargs=2, action='append', default=[], metavar=('SOURCE', 'TARGET'))
    parser.add_argument('--profile', type=Path)
    parser.add_argument('--entitlements', type=Path)
    parser.add_argument('--localized-info', type=Path, action='append', default=[])
    args = parser.parse_args()
    info = plistlib.loads(args.info.read_bytes())
    executable = info['CFBundleExecutable']
    if Path(executable).name != executable or executable in ['.', '..']:
        parser.error('CFBundleExecutable 必须是单个文件名。')
    args.output = args.output.resolve()
    args.output.mkdir(parents=True, exist_ok=True)
    architectures = ['arm', 'arm64'] if args.arch == 'universal' else [args.arch]
    binaries = [
        build(
            args.project.resolve(), args.runtime.resolve(), args.sdk.resolve(),
            Path(__file__).resolve().parent, args.output / arch, arch,
        )
        for arch in architectures
    ]
    with tempfile.TemporaryDirectory(prefix='wind-ipa-', dir=args.output) as temporary:
        bundle = Path(temporary) / 'Payload' / (executable + '.app')
        bundle.mkdir(parents=True)
        if args.assets:
            if not args.assets.is_dir():
                parser.error('--assets 必须是游戏的 Bundle 资源目录。')
            reserved = {'Info.plist', 'PkgInfo', executable, 'embedded.mobileprovision', '_CodeSignature'}
            if any((args.assets / name).exists() for name in reserved):
                parser.error('Bundle 资源目录不得覆盖程序、清单或签名文件。')
            shutil.copytree(args.assets, bundle, dirs_exist_ok=True)
        for strings in args.localized_info:
            destination = bundle / strings.parent.name / 'InfoPlist.strings'
            destination.parent.mkdir(exist_ok=True)
            if destination.exists():
                parser.error(f'Duplicate localized InfoPlist: {destination}')
            shutil.copyfile(strings, destination)
        if args.app_icons:
            stage_app_icons(args.app_icons, args.app_icon_name, bundle, info)
        for source, target in args.asset:
            destination = bundle / target
            if destination.parent != bundle / 'wind-assets' or destination.exists():
                parser.error(f'Invalid or conflicting packaged asset: {target}')
            destination.parent.mkdir(exist_ok=True)
            shutil.copy2(source, destination)
        if args.profile:
            shutil.copy2(args.profile, bundle / 'embedded.mobileprovision')
        trust = bundle / 'wind-https-trust'
        trust.mkdir()
        for name in ('isrg-root-x1.cer', 'certum-trusted-network-ca.cer'):
            shutil.copy2(Path(__file__).resolve().parent / 'Certificates' / name, trust / name)
        destination = bundle / executable
        if len(binaries) == 1:
            shutil.copy2(binaries[0], destination)
        else:
            run(['xcrun', 'lipo', '-create', *binaries, '-output', destination])
        info['MinimumOSVersion'] = '7.0'
        (bundle / 'Info.plist').write_bytes(plistlib.dumps(info))
        (bundle / 'PkgInfo').write_bytes(b'APPL????')
        signing = ['codesign', '--force', '--sign', args.sign, '--digest-algorithm=sha1,sha256']
        if args.entitlements:
            signing += ['--entitlements', args.entitlements]
        run([*signing, bundle])
        run(['codesign', '--verify', '--strict', '--all-architectures', bundle])
        ipa = args.output / (executable + '.ipa')
        with zipfile.ZipFile(ipa, 'w', compression=zipfile.ZIP_DEFLATED) as archive:
            for file in sorted(bundle.rglob('*')):
                if file.is_file():
                    archive.write(file, file.relative_to(temporary))
        print(ipa)


if __name__ == '__main__':
    main()
