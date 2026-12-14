#!/bin/sh
set -eu
usage='Usage: sh run-haiku.sh /absolute/path/to/libhostfxr.so'
[ "$#" -eq 1 ] || { echo "$usage" >&2; exit 2; }
case "$1" in /*) ;; *) echo "$usage" >&2; exit 2;; esac
cd -- "$(dirname -- "$0")"
root=$(pwd -P)
exec "$root/windengine-haiku" "$1" "$root/Hello.Haiku.runtimeconfig.json" "$root/Hello.Haiku.dll" 'Hello.Haiku.Entry, Hello.Haiku' Run
