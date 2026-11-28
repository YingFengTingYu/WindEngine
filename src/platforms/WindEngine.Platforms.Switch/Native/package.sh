#!/usr/bin/env bash
set -euo pipefail
runtime=$(realpath "$1")
managed=$(realpath "$2")
deko=$(realpath "$3")
mkdir -p "$4"
output=$(realpath "$4")
title=$5 author=$6 version=$7 icon=${8:-}
source=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
: "${DEVKITPRO:?Set DEVKITPRO to the prepared libnx toolchain}"
compiler="$DEVKITPRO/devkitA64/bin/aarch64-none-elf-gcc"
archiver="$DEVKITPRO/devkitA64/bin/aarch64-none-elf-ar"
flags=(-O2 -g -Wall -Wextra -Werror -march=armv8-a+crc+crypto -mtune=cortex-a57 -mtp=soft -ftls-model=local-exec -fPIE -ffunction-sections -fdata-sections -D__SWITCH__ -I"$DEVKITPRO/libnx/include" -I"$DEVKITPRO/portlibs/switch/include")
application_id=${10:-}
nacp_options=()
if [[ -n "$application_id" ]]; then
    [[ $application_id =~ ^[[:xdigit:]]{16}$ && $application_id != 0000000000000000 ]] || { echo "Expected a 16-digit WindSwitchApplicationId" >&2; exit 1; }
    flags+=("-DWIND_SWITCH_APPLICATION_ID=0x${application_id}ULL")
    nacp_options+=("--titleid=$application_id")
fi
for module in audio input platform main; do
    "$compiler" "${flags[@]}" -c "$source/$module.c" -o "$output/$module.o"
done
"$compiler" "${flags[@]}" -c "$deko/Native/deko3d.c" -o "$output/deko3d.o"
"$archiver" rcs "$output/libwind_switch_platform.a" "$output/audio.o" "$output/input.o" "$output/platform.o" "$output/deko3d.o"
mkdir -p "$output/pkgconfig"
cat > "$output/pkgconfig/wind-switch.pc" <<EOF
Name: wind-switch
Description: WindEngine libnx platform
Version: 1
Requires: egl
Libs: -L$output -lwind_switch_platform -L$DEVKITPRO/libnx/lib -ldeko3d -lstdc++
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
arguments=("$output/managed-probe.elf" "$output/application.nro" --nacp="$output/application.nacp" --romfsdir="$9")
if [[ -n "$icon" ]]; then
    arguments+=(--icon="$icon")
fi
"$DEVKITPRO/tools/bin/elf2nro" "${arguments[@]}"
