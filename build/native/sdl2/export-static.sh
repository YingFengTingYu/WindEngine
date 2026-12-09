#!/bin/sh
set -eu

output=$1
mkdir -p "$output"
"${STRIP:-strip}" --strip-debug build/.libs/libSDL2.a -o "$output/libWindEngineSDL2.a"

dependencies=$(sed -n "s/^dependency_libs='\(.*\)'$/\1/p" build/libSDL2.la)
test -n "$dependencies"
set -f
for argument in $dependencies; do
    case "$argument" in
        -lm|-ldl|-lrt|-lpthread|-pthread) printf '%s\n' "$argument" ;;
        -L*) ;; # Only system libraries remain. The publishing toolchain supplies their paths.
        *) printf 'Unexpected SDL2 static link dependency: %s\n' "$argument" >&2; exit 1 ;;
    esac
done > "$output/libWindEngineSDL2.a.link"
