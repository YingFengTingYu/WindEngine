# 构建原生依赖

在仓库根目录执行下列命令。构建输出放在 `artifacts/native/`。更新仓库内的预编译文件前，先通过相应检查。各构建入口校验固定版本的上游归档 SHA-256。

## HLSLcc（Windows x64）

使用带 C++ 工具链的 Visual Studio 和 CMake。命令行适配器支持 WindFX 使用的 GLSL 150、GLSL ES 100 和 GLSL ES 300。

```powershell
cmake -S build/native/hlslcc -B artifacts/native/hlslcc -A x64
cmake --build artifacts/native/hlslcc --config Release --target WindEngineHlslcc
```

用 `artifacts/native/hlslcc/Release/Hlslcc.exe` 更新 [着色器工具目录](../../tools/WindEngine.Shaders.Build/native/win-x64) 中的 `Hlslcc.exe`。

## UAM（Windows x64）

使用 Docker 的 Linux 容器构建。导出目录同时包含构建所用的 UAM、GCC 运行库和 MinGW-w64 授权声明。

```powershell
docker buildx build --output type=local,dest=artifacts/native/uam -f build/native/Dockerfile.uam build/native
& ./artifacts/native/uam/uam.exe --version
```

用导出的 `uam.exe` 更新[着色器工具目录](../../tools/WindEngine.Shaders.Build/native/win-x64)，并核对 [UAM 授权声明](../../licenses/components/Uam)。上游版本变化时，重新汇集相应版本的 Mesa 声明。

## SDL 2 动态库

各架构的 SDL 2 动态库随 [WindEngine.Platforms.SDL](../../src/platforms/WindEngine.Platforms.SDL/runtimes) 分发。Windows x86、x64 和 macOS 取自 [SDL 2.32.10 官方发布](https://github.com/libsdl-org/SDL/releases/tag/release-2.32.10)。更新时先核对官方归档的 SHA-256，再将下列文件放入对应的 `runtimes/<RID>/native/`。

| RID | 归档内的文件 | 归档 SHA-256 |
| --- | --- | --- |
| `win-x86` | `SDL2-2.32.10-win32-x86.zip` 中的 `SDL2.dll` | `d72b0728a315ab25ad43123b89baa2ab6fd7c335a43f737213685d29fd2aa4fe` |
| `win-x64` | `SDL2-2.32.10-win32-x64.zip` 中的 `SDL2.dll` | `6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb` |
| `osx` | `SDL2-2.32.10.dmg` 中的 `SDL2.framework/Versions/A/SDL2`，保存为 `libSDL2-2.0.dylib` | `4a7ac31640d70214e848f994be8a12849c0f97918a7e6c2e27a40036166d1a7f` |

Windows ARM64 使用同一发布中的源码包 `SDL2-2.32.10.tar.gz`。归档 SHA-256 是 `5f5993c530f084535c65a6879e9b26ad441169b3e25d789d83287040a9ca5165`。用装有 ARM64 C++ 工具链的 Visual Studio 和 CMake 构建，将生成的 `Release/SDL2.dll` 放入 `runtimes/win-arm64/native/`。

```powershell
cmake -S artifacts/native/SDL2-2.32.10 -B artifacts/native/sdl2-win-arm64 -A ARM64 `
    "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" -DSDL_STATIC=OFF -DSDL_SHARED=ON `
    -DSDL2_DISABLE_SDL2MAIN=ON -DSDL_LIBC=ON -DSDL_FORCE_STATIC_VCRT=ON
cmake --build artifacts/native/sdl2-win-arm64 --config Release --target SDL2
```

Linux glibc x64、ARM64 和 ARMv7 从官方源码构建，使用 Ubuntu 18.04 保持 glibc 2.27 基线。构建时检查 X11、Wayland、OpenGL 和 Vulkan。将输出目录 `linux_amd64`、`linux_arm64`、`linux_arm_v7` 中的 `libSDL2-2.0.so` 分别放入 `runtimes/linux-x64/native/`、`runtimes/linux-arm64/native/` 和 `runtimes/linux-arm/native/`。

```powershell
docker buildx build --platform linux/amd64,linux/arm64,linux/arm/v7 --output type=local,dest=artifacts/native/sdl2-glibc -f build/native/Dockerfile.sdl2-glibc build/native
```

## SDL 2 静态链接（NativeAOT）

用目标架构的工具链构建 SDL 2 静态库，然后将库的绝对路径传给 `WindEngineSdlStaticLibrary`。Linux 构建静态库和应用时使用同一套目标 libc ABI。macOS 和 Linux 的 CMake 构建会为 `.a` 同时生成 `.link`，记录所需的系统库和链接器参数。发布时将这两个文件放在一起。

通过 NuGet 引用 SDL 平台包时，发布设置会自动导入。通过 `ProjectReference` 引用源码时，参考 [Hello.SDL](../../samples/Hello.SDL/Hello.SDL.csproj) 导入 `WindEngine.Platforms.SDL.targets`。

Windows 需要安装 Visual Studio 的 C++ 工具链和 Windows SDK。各架构使用独立的 CMake 构建目录。`win-x64` 用 `-A x64`，`win-x86` 用 `-A Win32`，`win-arm64` 用 `-A ARM64`。

```powershell
cmake -S build/native/sdl2 -B artifacts/native/sdl2-win-x64 -A x64
cmake --build artifacts/native/sdl2-win-x64 --config Release --target SDL2-static
$sdl = (Resolve-Path artifacts/native/sdl2-win-x64/Release/WindEngineSDL2.lib).Path
dotnet publish samples/Hello.SDL -c Release -r win-x64 -p:PublishAot=true "-p:WindEngineSdlStaticLibrary=$sdl"
```

macOS 使用 Xcode 工具链和 CMake 3.24 或更新版本。`osx-arm64` 选择 `CMAKE_OSX_ARCHITECTURES=arm64`，`osx-x64` 选择 `CMAKE_OSX_ARCHITECTURES=x86_64`。

```bash
cmake -S build/native/sdl2 -B artifacts/native/sdl2-osx-arm64 -DCMAKE_BUILD_TYPE=Release -DCMAKE_OSX_ARCHITECTURES=arm64
cmake --build artifacts/native/sdl2-osx-arm64 --config Release --target SDL2-static
dotnet publish samples/Hello.SDL -c Release -r osx-arm64 -p:PublishAot=true \
    "-p:WindEngineSdlStaticLibrary=$PWD/artifacts/native/sdl2-osx-arm64/Release/libWindEngineSDL2.a"
```

Linux 的常规发布入口支持 `linux-x64`、`linux-arm64`、`linux-arm`、`linux-musl-x64` 和 `linux-musl-arm64`。安装目标 RID 的 .NET NativeAOT 工具链、CMake、C/C++ 编译器，以及所需 SDL 驱动的开发包。例如 X11/OpenGL 需要 X11、Xext 和 OpenGL 头文件。

```bash
cmake -S build/native/sdl2 -B artifacts/native/sdl2-linux-x64 -DCMAKE_BUILD_TYPE=Release
cmake --build artifacts/native/sdl2-linux-x64 --target SDL2-static --parallel
dotnet publish samples/Hello.SDL -c Release -r linux-x64 -p:PublishAot=true \
    "-p:WindEngineSdlStaticLibrary=$PWD/artifacts/native/sdl2-linux-x64/Release/libWindEngineSDL2.a"
```

RISC-V 64 和 LoongArch64 的 glibc、musl RID 使用 [WindEngine 的 Linux NativeAOT 工具链](../../tools/WindEngine.Publish/README.md)。在 Linux 上可将同一个 `-p:WindEngineSdlStaticLibrary=...` 参数传给 [publish-linux.sh](../../src/platforms/WindEngine.Platforms.SDL/native/publish-linux.sh)。使用 Windows 到 Linux 的发布 SDK 时，SDL 库的链接参数会传给 ELF 链接器。静态库若直接依赖桌面驱动库，构建和发布环境都需要能找到相应的目标架构库。

## SDL 2（Linux musl x64 和 Arm64）

使用 Docker 在 Alpine 3.17 上构建两个架构的共享库，保留 musl 1.2.3 基线。构建检查 X11、Wayland、OpenGL、Vulkan 和对应架构的 musl 依赖。编译时将构建目录映射为相对源码路径。

```powershell
docker buildx build --platform linux/amd64,linux/arm64 --output type=local,dest=artifacts/native/sdl2 -f build/native/Dockerfile.sdl2-musl build/native
```

用 `linux_amd64/libSDL2-2.0.so` 和 `linux_arm64/libSDL2-2.0.so` 分别更新 [SDL 原生库目录](../../src/platforms/WindEngine.Platforms.SDL/runtimes) 中 `linux-musl-x64/native/` 和 `linux-musl-arm64/native/` 下的对应文件。
