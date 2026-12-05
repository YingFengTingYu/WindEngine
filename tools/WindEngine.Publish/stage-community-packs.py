import argparse
from collections import defaultdict
from pathlib import Path, PurePosixPath
import posixpath
import shutil
import tarfile


def archive_path(name):
    path = PurePosixPath(posixpath.normpath(name))
    if path.is_absolute() or '..' in path.parts or '\\' in name or ':' in name:
        raise ValueError(f'Invalid SDK archive path {name!r}')
    return path.as_posix()


def resolve_file(member, members):
    seen = set()
    while member.issym() or member.islnk():
        name = archive_path(member.name)
        if name in seen:
            raise ValueError(f'Cyclic SDK archive link at {name}')
        seen.add(name)
        target = member.linkname
        if member.issym():
            target = posixpath.join(posixpath.dirname(name), target)
        member = members[archive_path(target)]
    if not member.isfile():
        raise ValueError(f'Expected an SDK archive file at {member.name}')
    return archive_path(member.name)


def stage_packs(archive_pathname, rid, destination):
    pack_names = (
        f'Microsoft.NETCore.App.Runtime.{rid}',
        f'Microsoft.NETCore.App.Runtime.NativeAOT.{rid}',
    )
    copies = defaultdict(list)
    found = set()
    with tarfile.open(archive_pathname, 'r:gz') as archive:
        members = {archive_path(member.name): member for member in archive.getmembers()}
        for name, member in members.items():
            parts = PurePosixPath(name).parts
            if len(parts) < 3 or parts[0] != 'packs' or parts[1] not in pack_names or member.isdir():
                continue
            found.add(parts[1])
            copies[resolve_file(member, members)].append(destination.joinpath(*parts[1:]))

    if found != set(pack_names):
        raise ValueError(f'Missing SDK packs for {rid}: {", ".join(set(pack_names) - found)}')

    # Copy linked payloads as regular files so Windows builds need no symlink privileges.
    with tarfile.open(archive_pathname, 'r|gz') as archive:
        for member in archive:
            targets = copies.pop(archive_path(member.name), [])
            if not targets:
                continue
            first, *remaining = targets
            first.parent.mkdir(parents=True, exist_ok=True)
            with archive.extractfile(member) as source, first.open('wb') as output:
                shutil.copyfileobj(source, output)
            for target in remaining:
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(first, target)
            if not copies:
                return
    raise ValueError(f'Missing SDK archive payloads for {rid}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('archive', type=Path)
    parser.add_argument('rid')
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    stage_packs(args.archive, args.rid, args.destination)
