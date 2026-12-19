#!/bin/sh
set -eu
usage='Usage: sh run-haiku.sh /absolute/path/to/libhostfxr.so [--smoke|--desktop-smoke]'
[ "$#" -eq 1 ] || [ "$#" -eq 2 ] || { echo "$usage" >&2; exit 2; }
case "$1" in /*) ;; *) echo "$usage" >&2; exit 2;; esac
entry=Run
if [ "$#" -eq 2 ]; then
    case "$2" in
        --smoke) entry=RunSmoke ;;
        --desktop-smoke) entry=RunDesktopSmoke ;;
        *) echo "$usage" >&2; exit 2 ;;
    esac
fi
cd -- "$(dirname -- "$0")"
root=$(pwd -P)
exec "$root/windengine-haiku" "$1" "$root/Hello.Haiku.runtimeconfig.json" "$root/Hello.Haiku.dll" 'Hello.Haiku.Entry, Hello.Haiku' "$entry"
