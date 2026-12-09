# 构建随包分发的原生工具

在仓库根目录执行下列命令。构建输出放在 `artifacts/native/`，通过检查后再更新仓库内的预编译文件。各构建入口校验固定版本的上游归档 SHA-256。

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

## SDL 2（Linux musl x64 和 Arm64）

使用 Docker 在 Alpine 3.17 上构建两个架构的共享库，保留 musl 1.2.3 基线。构建检查 X11、Wayland、OpenGL、Vulkan 和对应架构的 musl 依赖。编译时将构建目录映射为相对源码路径。

```powershell
docker buildx build --platform linux/amd64,linux/arm64 --output type=local,dest=artifacts/native/sdl2 -f build/native/Dockerfile.sdl2-musl build/native
```

用 `linux_amd64/libSDL2-2.0.so` 和 `linux_arm64/libSDL2-2.0.so` 分别更新 [SDL 原生库目录](../../src/platforms/WindEngine.Platforms.SDL/runtimes) 中 `linux-musl-x64/native/` 和 `linux-musl-arm64/native/` 下的对应文件。
