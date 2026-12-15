#!/usr/bin/env python3
"""Build and run the Metal pixel checks on a booted Apple Vision Pro simulator."""
import argparse
from pathlib import Path
import subprocess
import tempfile
import time

ROOT = Path(__file__).resolve().parent
APP = 'org.windengine.tests.rendereffectblend'
CASES = [
    ([], 'metal API 200, 4 color targets: PASS'),
    (['--compute'], 'Compute readback and same-frame draw passed'),
    (['--fonts'], 'PASS font readback on metal'),
    (['--msaa-fallback'], '23×19, requested 4×, actual 1×: PASS'),
    (['--textures'], 'PASS UastcLdr4x4.ktx2 -> astc4x4'),
    (['--services'], 'visionOS services: PASS'),
]


def simctl(*args, check=True):
    subprocess.run(['xcrun', 'simctl', *args], check=check, timeout=90)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('device', help='Booted visionOS simulator UDID')
    parser.add_argument('--runtime', type=Path, default=ROOT.parents[2] / 'NativeAOT_Apple')
    args = parser.parse_args()
    subprocess.run(['dotnet', 'msbuild', ROOT / 'RenderEffectBlend.csproj', '-restore', '-t:WindVisionOSPackage',
                    '-p:Configuration=Release', '-p:WindEngineTestTarget=visionos',
                    '-p:WindVisionRuntimeRoot=' + str(args.runtime.resolve())], check=True)
    simctl('install', args.device, ROOT / 'bin/Release/net11.0/visionossimulator-arm64/RenderEffectBlend.app')
    with tempfile.TemporaryDirectory() as folder:
        for index, (flags, expected) in enumerate(CASES):
            log = Path(folder) / f'{index}.log'
            with log.open('w') as stream, subprocess.Popen(
                    ['xcrun', 'simctl', 'launch', '--terminate-running-process', '--console',
                     args.device, APP, *flags], stdout=stream, stderr=subprocess.STDOUT) as process:
                try:
                    deadline = time.monotonic() + 45
                    while time.monotonic() < deadline:
                        output = log.read_text(errors='replace')
                        if expected in output:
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
