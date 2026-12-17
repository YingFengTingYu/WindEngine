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

各架构的 SDL 2 动态库随 [WindEngine.Hosts.SDL2](../../src/hosts/WindEngine.Hosts.SDL2/runtimes) 分发。Windows x86、x64 和 macOS 取自 [SDL 2.32.10 官方发布](https://github.com/libsdl-org/SDL/releases/tag/release-2.32.10)。更新时先核对官方归档的 SHA-256，再将下列文件放入对应的 `runtimes/<RID>/native/`。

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

预编译的 SDL 2 静态库保存在 `runtimes/<RID>/static/`，也随 `WindEngine.Hosts.SDL2` NuGet 包分发。仓库目前提供 Windows x86、x64、ARM64，macOS ARM64、x64，Linux glibc x64、ARM64、ARMv7，以及 Linux musl x64、ARM64。Linux RISC-V 64 和 LoongArch64 同时提供 glibc 和 musl 两种版本。使用 `WindEngineSdlStatic=true` 发布 NativeAOT 应用时，MSBuild 根据目标 RID 选择静态库。发布仍需对应的 NativeAOT 工具链。NativeAOT 在提供对应静态库时默认静态链接。普通托管构建以及显式设置 `-p:WindEngineSdlStatic=false` 的发布使用动态库。

```powershell
dotnet publish samples/Hello/hosts/Hello.SDL2 -c Release -r win-x64 -p:PublishAot=true -p:WindEngineSdlStatic=true
```

通过 NuGet 引用 SDL2 宿主包时，发布设置会自动导入。通过 `ProjectReference` 引用源码时，参考 [Hello.SDL2](../../samples/Hello/hosts/Hello.SDL2/Hello.SDL2.csproj) 导入 `WindEngine.Hosts.SDL2.targets`。

可通过 `-p:WindEngineSdlStaticLibrary=<路径>` 指定自备静态库。Linux 的静态库须匹配目标架构和 libc ABI。Linux 和 macOS 的 `.a` 与记录系统链接参数的 `.a.link` 须放在同一目录。RISC-V 64 和 LoongArch64 使用 [WindEngine 的 Linux NativeAOT 工具链](../../tools/WindEngine.Publish/README.md)，静态链接参数可传给 [publish-linux.sh](../../src/hosts/WindEngine.Hosts.SDL2/native/publish-linux.sh)。

### 更新预编译静态库

维护者在升级 SDL 2 源码或工具链时重新生成归档。Windows CMake 项目和 Linux Docker 构建均使用固定版本的官方 SDL 2 源码并校验 SHA-256。

Windows 需要安装 Visual Studio 的 C++ 工具链和 Windows SDK。各架构使用独立的 CMake 构建目录。`win-x64` 用 `-A x64`，`win-x86` 用 `-A Win32`，`win-arm64` 用 `-A ARM64`。

```powershell
cmake -S build/native/sdl2 -B artifacts/native/sdl2-win-x64 -A x64
cmake --build artifacts/native/sdl2-win-x64 --config Release --target SDL2-static
cmake --install artifacts/native/sdl2-win-x64 --config Release --prefix src/hosts/WindEngine.Hosts.SDL2/runtimes/win-x64/static
```

Linux 使用 Docker 导出 `.a` 和 `.a.link`。两种 libc 分别以 Ubuntu 18.04（glibc 2.27）和 Alpine 3.17（musl 1.2.3）为构建基线，并检查 X11、Wayland、OpenGL 和 Vulkan。

```powershell
docker buildx build --target static --platform linux/amd64,linux/arm64,linux/arm/v7 --output type=local,dest=artifacts/native/sdl2-static-glibc -f build/native/Dockerfile.sdl2-glibc build/native
docker buildx build --target static --platform linux/amd64,linux/arm64 --output type=local,dest=artifacts/native/sdl2-static-musl -f build/native/Dockerfile.sdl2-musl build/native
```

将 `linux_amd64`、`linux_arm64`、`linux_arm_v7` 下的两个文件复制到对应 RID 的 `static/`。glibc 对应 `linux-x64`、`linux-arm64`、`linux-arm`，musl 对应 `linux-musl-x64`、`linux-musl-arm64`。

RISC-V 64 和 LoongArch64 使用[发布 SDK 锁定的交叉工具链](../../tools/WindEngine.Publish/syslibs.json)。从匹配目标架构及 libc 的发行版准备桌面开发文件，包括 X11 和 X 扩展、Wayland、xkbcommon、OpenGL/EGL/GLES、Vulkan、ALSA、PulseAudio、udev 和 D-Bus。同时在构建主机安装 `pkg-config`、`wayland-scanner`、`make` 和 `curl`。交叉构建脚本从目标根目录读取桌面开发文件，沿用交叉工具链的 libc，并检查 X11、Wayland、OpenGL、Vulkan 和桌面驱动的动态加载设置。

```bash
CC=/path/to/riscv64-buildroot-linux-gnu-gcc \
    bash build/native/sdl2/build-linux-cross.sh /path/to/riscv64-root usr/lib/riscv64-linux-gnu artifacts/native/sdl2-static-riscv64
```

第二个参数是目标根目录下的库目录。LoongArch64 glibc 通常用 `usr/lib/loongarch64-linux-gnu`，Alpine musl 用 `usr/lib`。将归档和 `.link` 复制到相应 RID 的 `static/`。

macOS 使用 Xcode 和 CMake 3.24 或更新版本。静态库的部署目标与随包分发的 ARM64 动态库一致，设为 macOS 11.0。`osx-arm64` 用 `CMAKE_OSX_ARCHITECTURES=arm64`，`osx-x64` 用 `CMAKE_OSX_ARCHITECTURES=x86_64`。验证后将 `.a` 和 `.a.link` 一并复制到对应 RID 的 `static/`。构建自备 Linux 库时同样可使用 CMake，须安装期望启用的驱动开发包，并针对目标 libc 配置工具链。

```bash
cmake -S build/native/sdl2 -B artifacts/native/sdl2-osx-arm64 \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0
cmake --build artifacts/native/sdl2-osx-arm64 --target SDL2-static
cmake --install artifacts/native/sdl2-osx-arm64 --prefix artifacts/native/sdl2-static-osx-arm64
```

## SDL 2（Linux musl x64 和 Arm64）

使用 Docker 在 Alpine 3.17 上构建两个架构的共享库，保留 musl 1.2.3 基线。构建检查 X11、Wayland、OpenGL、Vulkan 和对应架构的 musl 依赖。编译时将构建目录映射为相对源码路径。

```powershell
docker buildx build --platform linux/amd64,linux/arm64 --output type=local,dest=artifacts/native/sdl2 -f build/native/Dockerfile.sdl2-musl build/native
```

用 `linux_amd64/libSDL2-2.0.so` 和 `linux_arm64/libSDL2-2.0.so` 分别更新 [SDL 原生库目录](../../src/hosts/WindEngine.Hosts.SDL2/runtimes) 中 `linux-musl-x64/native/` 和 `linux-musl-arm64/native/` 下的对应文件。
