#!/usr/bin/env bash
set -euo pipefail
: "${WIND_LINUX_CC:?Set the target GCC executable}"
: "${WIND_LINUX_TARGET_LIBRARIES:?Set the target native library directory}"
arguments=("-L$WIND_LINUX_TARGET_LIBRARIES" "-Wl,-rpath-link,$WIND_LINUX_TARGET_LIBRARIES")
if [[ -n "${WIND_LINUX_LINKER_PREFIX:-}" ]]; then
    arguments+=("-B$WIND_LINUX_LINKER_PREFIX/")
fi
for argument in "$@"; do
    case "$argument" in
        --target=*) ;; # GCC gets the target from its executable; this is a Clang-only option.
        *) arguments+=("$argument") ;;
    esac
done
exec "$WIND_LINUX_CC" "${arguments[@]}"
