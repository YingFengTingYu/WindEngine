#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 ]]; then
    echo 'Usage: CC=target-gcc bash build-linux-cross.sh TARGET_DESKTOP_ROOT TARGET_LIBDIR OUTPUT_DIR' >&2
    exit 2
fi

: "${CC:?Set CC to the target GCC executable}"
script_dir=$(dirname "$(realpath "$0")")
desktop_root=$(realpath "$1")
target_libdir=$2
output_dir=$(realpath -m "$3")
desktop_libdir="$desktop_root/$target_libdir"
target_include_dir="/usr/include/${target_libdir##*/}"
libc_libdir=$(dirname "$("$CC" -print-file-name=libc.so)")
AR=$("$CC" -print-prog-name=ar)
RANLIB=$("$CC" -print-prog-name=ranlib)
STRIP=$("$CC" -print-prog-name=strip)
export AR RANLIB STRIP

# Read only target desktop packages. Prefer the cross toolchain's libc headers and link libraries.
export PKG_CONFIG_PATH=
export PKG_CONFIG_SYSROOT_DIR="$desktop_root"
export PKG_CONFIG_LIBDIR="$desktop_libdir/pkgconfig:$desktop_root/usr/share/pkgconfig"
export PKG_CONFIG_SYSTEM_INCLUDE_PATH="/usr/include:$target_include_dir"
export CPPFLAGS="-idirafter $desktop_root/usr/include -idirafter $desktop_root$target_include_dir"
export LDFLAGS="-L$libc_libdir -L$desktop_libdir -Wl,-rpath-link,$desktop_libdir -Wl,--allow-shlib-undefined"
pkg-config --print-errors --exists x11 egl 'wayland-client >= 1.18' wayland-egl wayland-cursor xkbcommon
wayland_scanner=$(command -v wayland-scanner)

work_dir=$(mktemp -d)
trap 'rm -rf -- "$work_dir"' EXIT
cd "$work_dir"
archive=SDL2-2.32.10.tar.gz
curl -fsSL --retry 3 -o "$archive" "https://github.com/libsdl-org/SDL/releases/download/release-2.32.10/$archive"
echo "5f5993c530f084535c65a6879e9b26ad441169b3e25d789d83287040a9ca5165  $archive" | sha256sum -c -
tar -xf "$archive"
cd SDL2-2.32.10

export CFLAGS="-O2 -ffile-prefix-map=$PWD=SDL2-2.32.10"
./configure --host="$("$CC" -dumpmachine)" --enable-static --disable-shared --with-pic --disable-rpath \
    --enable-x11-shared --enable-wayland-shared --enable-alsa-shared --enable-pulseaudio-shared >configure-output.log 2>&1 \
    || { tail -n 80 configure-output.log >&2; exit 1; }

for feature in SDL_VIDEO_DRIVER_X11 SDL_VIDEO_DRIVER_WAYLAND SDL_VIDEO_OPENGL SDL_VIDEO_VULKAN \
    SDL_VIDEO_DRIVER_X11_DYNAMIC SDL_VIDEO_DRIVER_WAYLAND_DYNAMIC; do
    grep -q "^#define $feature " include/SDL_config.h \
        || { printf 'SDL2 build is missing %s\n' "$feature" >&2; exit 1; }
done

make -j "$(nproc)" build/libSDL2.la WAYLAND_SCANNER="$wayland_scanner" >build-output.log 2>&1 \
    || { tail -n 80 build-output.log >&2; exit 1; }
sh "$script_dir/export-static.sh" "$output_dir"
