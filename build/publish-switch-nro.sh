#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 ]]; then
    echo 'Usage: publish-switch-nro.sh <game-root> <game.csproj> <output.nro>' >&2
    exit 2
fi
engine=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
repo=$(realpath -- "$1")
project=$(realpath -- "$2")
[[ -d $repo && -f $project && $project == "$repo/"* ]] || { echo 'Project must be inside game-root.' >&2; exit 2; }
mkdir -p -- "$(dirname "$3")"
output=$(realpath -m -- "$3")
work=$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/windengine-libnx.XXXXXXXX")
trap 'rm -rf -- "$work"' EXIT
lock="$engine/tools/WindEngine.Publish/toolchains.json"
repository=$(jq -er .libnxRuntime.repository "$lock")
revision=$(jq -er .libnxRuntime.commit "$lock")
[[ $revision =~ ^[0-9a-f]{40}$ ]]
runtime="$work/runtime"
git init -q "$runtime"
git -C "$runtime" fetch --depth 1 --no-tags "$repository.git" "$revision"
git -C "$runtime" checkout --detach "$revision"

managed_dockerfile="$runtime/ports/libnx/Dockerfile.managed"
base_image=$(awk '$1 == "FROM" && $2 ~ /^nativeaot-libnx-build:/ { print $2 }' "$managed_dockerfile")
[[ $base_image =~ ^nativeaot-libnx-build:([0-9]+\.[0-9]+\.[0-9]+)$ ]]
runtime_version=${BASH_REMATCH[1]}
docker build --tag "$base_image" "$runtime/ports/libnx"
# WindEngine.Pack runs on .NET 10 even when the game is built with the .NET 11 SDK.
{
    cat "$managed_dockerfile"
    printf '\nCOPY --from=mcr.microsoft.com/dotnet/runtime:10.0.15 /usr/share/dotnet/shared/Microsoft.NETCore.App/ /opt/dotnet/shared/Microsoft.NETCore.App/\n'
} | docker build --iidfile "$work/managed-image" --file - \
    --build-arg "DOTNET_SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:$(dotnet --version)" "$runtime/ports/libnx"
# Bind the game, the job-local feed and the NuGet cache at their host paths.
mounts=(--volume "$repo:$repo")
if [[ -n ${RestoreConfigFile:-} ]]; then
    RestoreConfigFile=$(realpath -- "$RestoreConfigFile")
    config_root=$(dirname "$RestoreConfigFile")
    if [[ $config_root != "$repo" ]]; then mounts+=(--volume "$config_root:$config_root"); fi
fi
NUGET_PACKAGES=${NUGET_PACKAGES:-$work/packages}
mkdir -p -- "$NUGET_PACKAGES"
NUGET_PACKAGES=$(realpath -- "$NUGET_PACKAGES")
export NUGET_PACKAGES RestoreConfigFile
docker run --rm --user "$(id -u):$(id -g)" --env HOME=/tmp \
    --env WindEngineVersion --env RestoreConfigFile --env NUGET_PACKAGES \
    --volume "$runtime:/runtime" "${mounts[@]}" --volume "$NUGET_PACKAGES:$NUGET_PACKAGES" \
    "$(cat "$work/managed-image")" bash -ec '
    bash ports/libnx/build-runtime.sh
    bash ports/libnx/build-host-jit.sh
    bash ports/libnx/generate-interop-list.sh
    cd "$1"
    dotnet msbuild "$3" -restore -t:WindSwitchPackage \
        -p:Configuration=Release -p:WindSwitchPublish=true -p:WindSwitchPackageFormat=Nro \
        -p:RuntimeIdentifier=linux-arm64 -p:PublishAot=true "-p:RuntimeFrameworkVersion=$2" \
        -p:InvariantGlobalization=true -p:LibnxRuntimeRoot=/runtime -p:WindSwitchOutput=/runtime/player \
        -p:ArtifactsPath=/runtime/game-build
' _ "$repo" "$runtime_version" "$project"

nro="$runtime/player/application.nro"
python3 - "$nro" <<'PY'
import struct
import sys
from pathlib import Path

path = Path(sys.argv[1])
with path.open('rb') as nro:
    nro.seek(16)
    if nro.read(4) != b'NRO0':
        raise SystemExit('Invalid Switch NRO header.')
    nro.seek(24)
    asset_offset, = struct.unpack('<I', nro.read(4))
    nro.seek(asset_offset)
    if nro.read(4) != b'ASET':
        raise SystemExit('The Switch NRO has no asset section.')
    nro.seek(asset_offset + 40)
    romfs_offset, romfs_size = struct.unpack('<QQ', nro.read(16))
    if not romfs_offset or not romfs_size or asset_offset + romfs_offset + romfs_size > path.stat().st_size:
        raise SystemExit('The Switch NRO has no valid embedded RomFS.')
PY
cp -- "$nro" "$output"
