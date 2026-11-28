#!/usr/bin/env bash
set -euo pipefail
if [[ $# -lt 3 ]]; then
    echo "Usage: bash publish-linux.sh <game.csproj> <linux RID> <output> [dotnet options]" >&2
    exit 2
fi
project=$(realpath "$1")
rid=$2
mkdir -p "$3"
output=$(realpath "$3")
shift 3
configuration=${WIND_CONFIGURATION:-Release}
build_directory="${output}.wind-build"
source=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
case "$rid" in
    linux-x64 | linux-arm64 | linux-musl-x64 | linux-musl-arm64)
        dotnet publish "$project" -c "$configuration" -r "$rid" -o "$output" -p:PublishAot=true "$@"
        ;;
    linux-loongarch64 | linux-musl-loongarch64 | linux-riscv64 | linux-musl-riscv64)
        : "${WIND_LINUX_RUNTIME_PACK:?Set the prepared NativeAOT runtime pack directory}"
        : "${WIND_LINUX_ILC:?Set the prepared compiler tools directory (contains ilc)}"
        : "${WIND_LINUX_CC:?Set the target GCC executable}"
        : "${WIND_LINUX_AR:?Set the target archiver executable}"
        : "${WIND_LINUX_OBJCOPY:?Set the target objcopy executable}"
        : "${WIND_LINUX_TARGET_LIBRARIES:?Set target OpenSSL/zlib and other native library directory}"
        runtime_pack=$(realpath "$WIND_LINUX_RUNTIME_PACK")
        runtime_root="$runtime_pack/runtimes/$rid"
        ilc=$(realpath "$WIND_LINUX_ILC")
        sysroot=${WIND_LINUX_SYSROOT:-$("$WIND_LINUX_CC" -print-sysroot)}
        for required in "$runtime_root/native" "$runtime_root/lib/net10.0" "$ilc/ilc" "$WIND_LINUX_CC" "$WIND_LINUX_AR" "$WIND_LINUX_OBJCOPY" "$sysroot" "$WIND_LINUX_TARGET_LIBRARIES"; do
            [[ -e "$required" ]] || {
                echo "Missing toolchain prerequisite: $required" >&2
                exit 1
            }
        done
        # NuGet extraction need not preserve executable bits. Execute our copy in the build directory.
        mkdir -p "$build_directory"
        cp "$source/gcc-link.sh" "$build_directory/gcc-link.sh"
        chmod +x "$build_directory/gcc-link.sh"
        export WIND_LINUX_CC WIND_LINUX_TARGET_LIBRARIES
        # Game libraries are built without the community RID; only the final executable is AOT-compiled.
        dotnet restore "$project" --artifacts-path "$build_directory/artifacts" -p:PublishAot=false "$@"
        dotnet build "$project" -c "$configuration" --artifacts-path "$build_directory/artifacts" --no-restore -p:PublishAot=false "$@"
        dotnet restore "$project" --artifacts-path "$build_directory/artifacts" -r "$rid" --force-evaluate --no-dependencies -p:PublishAot=true "$@"
        dotnet publish "$project" -c "$configuration" --artifacts-path "$build_directory/artifacts" -r "$rid" -o "$output" --no-restore \
            -p:PublishAot=true -p:SelfContained=true -p:BuildProjectReferences=false -p:InvariantGlobalization=true \
            -p:CppCompilerAndLinker="$build_directory/gcc-link.sh" -p:CppLibCreator="$WIND_LINUX_AR" \
            -p:IlcFrameworkNativePath="$runtime_root/native/" -p:IlcFrameworkPath="$runtime_root/lib/net10.0/" \
            -p:IlcHostPackagePath="$ilc/" -p:IlcSdkPath="$runtime_root/native/" -p:IlcToolsPath="$ilc/" \
            -p:LinkerFlavor=bfd -p:ObjCopyName="$WIND_LINUX_OBJCOPY" -p:PublishAotUsingRuntimePack=false \
            -p:RuntimePackagePath="$runtime_pack" -p:SysRoot="$sysroot" "$@"
        ;;
    *)
        echo "Unsupported Linux RID: $rid" >&2
        exit 2
        ;;
esac
# This also serves source-checkout samples, whose project references do not import NuGet native assets.
bundled="$source/../runtimes/$rid/native/libSDL2-2.0.so"
if [[ -f "$bundled" ]]; then
    cp "$bundled" "$output/libSDL2-2.0.so"
fi
echo "Published $rid: $output"
