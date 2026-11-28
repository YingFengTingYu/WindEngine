"""Verify asset placement, storage method and bytes in a finished APK."""

import argparse
import hashlib
from pathlib import Path
from zipfile import ZIP_STORED, ZipFile


def digest(stream):
    result = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b''):
        result.update(block)
    return result.digest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('apk', type=Path)
    parser.add_argument('resource_directory', type=Path, help='wind-assets directory from the host build')
    args = parser.parse_args()
    expected = {'assets/' + file.name: file for file in args.resource_directory.iterdir() if file.suffix in ('.bundle', '.catalog')}
    if 'assets/engine.catalog' not in expected:
        parser.error('The host resource directory must contain engine.catalog')

    with ZipFile(args.apk) as apk:
        entries = [item for item in apk.infolist() if item.filename.endswith(('.bundle', '.catalog'))]
        if sorted(item.filename for item in entries) != sorted(expected):
            parser.error(f'Unexpected asset inventory: {[item.filename for item in entries]}')
        for item in entries:
            if item.compress_type != ZIP_STORED:
                parser.error(f'{item.filename} uses outer ZIP compression')
            with apk.open(item) as actual, expected[item.filename].open('rb') as source:
                if digest(actual) != digest(source):
                    parser.error(f'{item.filename} differs from the build output')
        print(f'PASS: {len(entries)} asset files, each stored once, all hashes match.')


if __name__ == '__main__':
    main()
