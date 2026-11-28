#!/usr/bin/env bash
set -euo pipefail
runtime=$(realpath "$1")
managed=$(realpath "$2")
deko=$(realpath "$3")
mkdir -p "$4"
output=$(realpath "$4")
title=$5 author=$6 version=$7 icon=${8:-}
format=${13:-Nro}
keyset=${14:-}
packer=${15:-hacbrewpack}
application_id=${10:-}
case "${format,,}" in
    nro) ;;
    nsp)
        [[ "$application_id" =~ ^01[[:xdigit:]]{10}0000$ ]] || { echo "NSP requires a valid WindSwitchApplicationId." >&2; exit 1; }
        [[ -n "$keyset" && -f "$keyset" ]] || { echo "NSP requires WindSwitchKeysPath for a local prod.keys file." >&2; exit 1; }
        keyset=$(realpath "$keyset")
        assets=$(realpath "$9")
        if [[ "$keyset" == "$assets/"* ]]; then
            echo "Keep prod.keys outside the game RomFS directory." >&2; exit 1
        fi
        packer=$(command -v "$packer") || { echo "Install hacbrewpack or set WindSwitchNspPacker." >&2; exit 1; }
        packer=$(realpath "$packer")
        ;;
    *) echo "WindSwitchPackageFormat must be Nro or Nsp." >&2; exit 1 ;;
esac
source=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
: "${DEVKITPRO:?Set DEVKITPRO to the prepared libnx toolchain}"
compiler="$DEVKITPRO/devkitA64/bin/aarch64-none-elf-gcc"
archiver="$DEVKITPRO/devkitA64/bin/aarch64-none-elf-ar"
flags=(-O2 -g -Wall -Wextra -Werror -march=armv8-a+crc+crypto -mtune=cortex-a57 -mtp=soft -ftls-model=local-exec -fPIE -ffunction-sections -fdata-sections -D__SWITCH__ -I"$DEVKITPRO/libnx/include" -I"$DEVKITPRO/portlibs/switch/include")
nacp_options=()
if [[ -n "$application_id" ]]; then
    [[ $application_id =~ ^[[:xdigit:]]{16}$ && $application_id != 0000000000000000 ]] || { echo "Expected a 16-digit WindSwitchApplicationId" >&2; exit 1; }
    flags+=("-DWIND_SWITCH_APPLICATION_ID=0x${application_id}ULL")
    nacp_options+=("--titleid=$application_id")
fi
# The shipped PEM is byte-for-byte pinned. Mbed TLS uses it in addition to libnx trust.
expected=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["sha256"])' "$source/ca-bundle.lock.json")
printf '%s  %s\n' "$expected" "$source/cacert.pem" | sha256sum --check --status
for module in audio input platform main https tls_verify; do
    "$compiler" "${flags[@]}" -c "$source/$module.c" -o "$output/$module.o"
done
"$compiler" -c "$source/ca-bundle.S" -Xassembler -I -Xassembler "$source" -o "$output/ca-bundle.o"
"$compiler" "${flags[@]}" -c "$deko/Native/deko3d.c" -o "$output/deko3d.o"
"$archiver" rcs "$output/libwind_switch_platform.a" "$output/audio.o" "$output/input.o" "$output/platform.o" "$output/https.o" "$output/tls_verify.o" "$output/ca-bundle.o" "$output/deko3d.o"
mkdir -p "$output/pkgconfig"
cat > "$output/pkgconfig/wind-switch.pc" <<EOF
Name: wind-switch
Description: WindEngine libnx platform
Version: 1
Requires: egl
Libs: -L$output -lwind_switch_platform -L$DEVKITPRO/libnx/lib -ldeko3d -lmbedx509 -lmbedcrypto -lstdc++
EOF
export PKG_CONFIG_PATH="$output/pkgconfig${PKG_CONFIG_PATH:+:$PKG_CONFIG_PATH}"
export LIBNX_MANAGED_OBJECT="$managed"
export LIBNX_PROBE_HOST="$source/main.c"
export LIBNX_PROBE_HOST_OBJECT="$output/main.o"
export LIBNX_PROBE_OUTPUT="$output"
export LIBNX_PROBE_PKG_CONFIG=wind-switch
export LIBNX_SKIP_NRO=1
bash "$runtime/ports/libnx/link-managed-probe.sh"
"$DEVKITPRO/tools/bin/nacptool" --create "$title" "$author" "$version" "$output/application.nacp" "${nacp_options[@]}"
if [[ -n "$application_id" ]]; then
    python3 "$source/save-metadata.py" "$output/application.nacp" "${11:?user save size}" "${12:?journal size}"
fi
if [[ ${format,,} == nro ]]; then
    arguments=("$output/managed-probe.elf" "$output/application.nro" --nacp="$output/application.nacp" --romfsdir="$9")
    if [[ -n "$icon" ]]; then arguments+=(--icon="$icon"); fi
    "$DEVKITPRO/tools/bin/elf2nro" "${arguments[@]}"
else
    stage=$(mktemp -d "$output/.nsp-XXXXXXXX")
    trap 'rm -rf -- "$stage"' EXIT
    mkdir -- "$stage/exefs" "$stage/control"
    "$DEVKITPRO/tools/bin/elf2nso" "$output/managed-probe.elf" "$stage/exefs/main"
    sed "s/@TITLE_ID@/${application_id,,}/g" "$source/nsp-program.json" > "$stage/program.json"
    "$DEVKITPRO/tools/bin/npdmtool" "$stage/program.json" "$stage/exefs/main.npdm"
    cp -- "$output/application.nacp" "$stage/control/control.nacp"
    if [[ -n "$icon" ]]; then cp -- "$icon" "$stage/control/icon_AmericanEnglish.dat"; fi
    # Some hacBrewPack builds print key material. Keep tool output out of build logs.
    if ! (cd "$stage" && "$packer" --nspdir "$stage" --nologo --nopatchnacplogo --keygeneration 1 --romfsdir "$assets" -k "$keyset") >/dev/null 2>&1; then
        echo "hacBrewPack failed. Check the supplied prod.keys and packer version." >&2
        exit 1
    fi
    candidate="$stage/${application_id,,}.nsp"
    [[ -s "$candidate" && $(head -c 4 "$candidate") == PFS0 ]] || { echo "Expected an NSP from hacBrewPack." >&2; exit 1; }
    mv -f -- "$candidate" "$output/application.nsp"
fi
