#!/usr/bin/env python3
"""Build and run the Metal pixel checks on a booted Apple Vision Pro simulator."""
import argparse
import hashlib
import json
from pathlib import Path
import plistlib
import re
import subprocess
import tempfile
import time

ROOT = Path(__file__).resolve().parent
APP = 'org.windengine.tests.rendereffectblend'
CASES = [
    ([], '4 color targets: PASS'),
    (['--compute'], 'Compute readback and same-frame draw passed'),
    (['--fonts'], 'PASS font readback on metal'),
    (['--msaa-fallback'], '23×19, requested 4×, actual 1×: PASS'),
    (['--textures'], 'PASS UastcLdr4x4.ktx2 -> astc4x4'),
    (['--services', '--diagnostics'], 'visionOS services: PASS'),
    (['--editor'], 'visionOS UIKit edits, composition and focus: PASS'),
]


def simctl(*args, check=True):
    subprocess.run(['xcrun', 'simctl', *args], check=check, timeout=90)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('device', help='Booted visionOS simulator UDID')
    parser.add_argument('--runtime', type=Path, help=argparse.SUPPRESS)  # Older SDK checks also pass this with --sdk.
    parser.add_argument('--sdk', action='store_true', help='Use the installed visionOS workload (default)')
    args = parser.parse_args()
    project = ROOT / 'RenderEffectBlend.csproj'
    props = ['-p:WindEngineTestTarget=visionos', '-p:Configuration=Release']
    if args.runtime and not args.sdk:
        parser.error('Install the visionOS workload and use --sdk.')
    props += ['-p:RuntimeIdentifier=visionossimulator-arm64']
    fields = 'TargetDir,IntermediateOutputPath,VisionOSPackRoot,VisionOSBaseFramework'
    values = json.loads(subprocess.check_output(
        ['dotnet', 'msbuild', project, '-nologo', *props, '-getProperty:' + fields]))['Properties']
    platform = Path(values['TargetDir']) / 'Microsoft.visionOS.dll'
    expected = Path(values['VisionOSPackRoot']) / 'lib' / values['VisionOSBaseFramework'] / platform.name
    pin = json.loads((ROOT.parents[1] / 'provenance/platform-toolchains.json').read_text())['visionOS']
    if (Path(values['VisionOSPackRoot']).resolve().name != pin['workloadVersion']
            or not expected.is_file()
            or hashlib.sha256(expected.read_bytes()).hexdigest() != pin['platformAssemblySha256']):
        raise RuntimeError(f"Expected the visionOS workload from {pin['tag']}. See docs/platforms/visionOS.md.")
    subprocess.run(['dotnet', 'build', project, '-m:1', *props], check=True)
    inputs = ROOT / values['IntermediateOutputPath'].replace('\\', '/') / 'visionos.registrar.inputs'
    references = [Path(line.split('=', 1)[1]).resolve()
                  for line in inputs.read_text(encoding='utf-8-sig').splitlines() if line.startswith('reference=')]
    if (expected.resolve() not in references or platform.read_bytes() != expected.read_bytes()
            or any(path.name == 'NativeAOT.visionOS.dll' for path in references)):
        raise RuntimeError('Expected the Microsoft.visionOS assembly from the installed workload')
    link = inputs.with_name('visionos.inputs').read_text(encoding='utf-8-sig').splitlines()
    sources = [Path(line[7:]).resolve() for line in link if line.startswith('Source=')]
    registrar = inputs.with_name('visionos.registrar.m')
    if sources != [registrar.resolve()]:
        raise RuntimeError(f'Unexpected engine native sources: {sources}')
    native = registrar.read_text()
    for callback in ('WindScene', 'WindView : MTKView', 'drawInMTKView:', 'touchesBegan:', 'textViewDidChange:',
                     'didPickDocumentsAtURLs:', 'presentationControllerDidDismiss:', 'accessibilityActivate',
                     'didFinishSpeechUtterance:', 'didReceiveNotificationResponse:'):
        if callback not in native:
            raise RuntimeError(f'Missing SDK registration for {callback}')
    print(f'Checked compiler reference and platform assembly {expected.resolve()}', flush=True)
    app = Path(values['TargetDir']) / 'RenderEffectBlend.app'
    info = plistlib.loads((app / 'Info.plist').read_bytes())
    scenes = info['UIApplicationSceneManifest']['UISceneConfigurations']['UIWindowSceneSessionRoleApplication']
    if info['CFBundleIdentifier'] != APP or scenes[0]['UISceneDelegateClassName'] != 'WindScene':
        raise RuntimeError('Unexpected app identity or window scene delegate')
    subprocess.run(['codesign', '--verify', '--strict', app], check=True)
    simctl('install', args.device, app)
    with tempfile.TemporaryDirectory() as folder:
        for index, (flags, expected) in enumerate(CASES):
            log = Path(folder) / f'{index}.log'
            with log.open('w') as stream, subprocess.Popen(
                    ['xcrun', 'simctl', 'launch', '--terminate-running-process', '--console-pty',
                     args.device, APP, *flags], stdout=stream, stderr=subprocess.STDOUT) as process:
                try:
                    deadline = time.monotonic() + 45
                    while time.monotonic() < deadline:
                        output = log.read_text(errors='replace')
                        diagnostics = '--diagnostics' in flags
                        if not diagnostics and '[Host] present=' in output:
                            raise RuntimeError(f'Unexpected visionOS host diagnostics: {output}')
                        if expected in output and (not diagnostics or re.search(
                                r'\[Host\] present=1 .* audio=\d+ audible=\d+ invalid=\d+', output)):
                            if not flags:
                                msl = re.search(r'Metal command queue (?:classic|4), MSL (\d+)', output)
                                if not msl or int(msl[1]) < 200 or f'metal API {msl[1]}, {expected}' not in output:
                                    raise RuntimeError(f'Unexpected Metal shader API: {output}')
                            print(output, flush=True)
                            break
                        if process.poll() is not None or 'Exception' in output or 'failed assertion' in output:
                            raise RuntimeError(output)
                        time.sleep(0.25)
                    else:
                        raise TimeoutError(f'Expected {expected}, got {output}')
                finally:
                    simctl('terminate', args.device, APP, check=False)
                    if process.poll() is None:
                        process.terminate()


if __name__ == '__main__':
    main()
