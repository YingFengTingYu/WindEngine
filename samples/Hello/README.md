# Hello

`platforms/` 放原生平台入口，`hosts/` 放第三方宿主入口，`src/Hello.Client/` 放共用的 Application 和循环探针，`assets/` 放资源清单及字体样式。资源构建、热更新、粒子和模组等专项示例在 `examples/`。

## PS Vita

安装 [NativeAOT_vita](https://github.com/YingFengTingYu/NativeAOT_vita/tree/codex/vita/ports/vita) 工作负载。在仓库根目录运行下面的命令，Vita 入口与其他平台共用 Hello.Client 的多语言字体示例。

```powershell
dotnet publish samples/Hello/platforms/Hello.Vita.Homebrew -c Release
dotnet run --project samples/Hello/platforms/Hello.Vita.Homebrew -c Release "-p:Vita3KPath=$exe"
```

将 `$exe` 设为独立便携 Vita3K 的完整路径。安装包位于 `samples/Hello/platforms/Hello.Vita.Homebrew/bin/Release/net11.0-vita/publish/Hello.Vita.Homebrew.vpk`。源码构建和本地 NuGet 用法见 [Vita](../../docs/platforms/Vita.md)。

## Windows Native AOT

在仓库根目录运行。先用 `./build/pack-local.ps1 -Platforms @('Windows')` 准备本地 NuGet 包。

```powershell
$helloProject = 'samples/Hello/platforms/Hello.Windows'
dotnet publish $helloProject -c Release -r win-x64 -o artifacts/hello/win-x64
& ./artifacts/hello/win-x64/Hello.Windows.exe Direct3D11 60

dotnet publish $helloProject -c Release -r win-x86 -o artifacts/hello/win-x86
& ./artifacts/hello/win-x86/Hello.Windows.exe Direct3D9 60
```

Release 的 `win-x86` 版本通过 YY-Thunks 和 VC-LTL 针对 Windows XP 5.1 链接，运行时可选 Direct3D9。发布时一起分发 EXE、`Game.content` 和 `licenses/`。

Web、旧版 iOS、OpenHarmony 和 Switch 使用各自的 Native AOT 工具链。各平台发布入口见 [平台包与发布](../../docs/平台包与发布.md)。

### Avalonia 控件宿主

```powershell
dotnet run --project samples/Hello/hosts/Hello.Avalonia
```

[Hello.Avalonia](hosts/Hello.Avalonia) 在 Avalonia 12 窗口里嵌入一个可交互的风筝场景。可以拖动风筝或按方向键移动它，用上方的按钮暂停和重置。运行时需要可用的 OpenGL 或 OpenGL ES 上下文。详见 [控件接入说明](../../src/hosts/WindEngine.Hosts.Avalonia/README.md)。

### SDL3 桌面宿主

```powershell
dotnet run --project samples/Hello/hosts/Hello.SDL3 -- Auto 120 --msaa
```

[Hello.SDL3](hosts/Hello.SDL3) 使用独立的 SDL GPU 图形库。首个参数可选 `Auto`、`Direct3D12`、`Metal` 或 `Vulkan`。第二个参数限制帧数，省略后手动关闭。支持的系统和动态库见 [SDL3 发布说明](../../docs/platforms/桌面与UWP.md#sdl3)。

### SDL2 桌面宿主

```powershell
dotnet run --project samples/Hello/hosts/Hello.SDL2 -- OpenGL 60
```

[Hello.SDL2](hosts/Hello.SDL2) 使用 `WindEngine.Hosts.SDL2`。动态库和 NativeAOT 静态链接选项见 [SDL2 发布说明](../../docs/platforms/桌面与UWP.md#sdl2)。

### 原生 Linux（X11 / OpenGL ES）

```bash
dotnet run --project samples/Hello/platforms/Hello.Linux
```

该入口不引用 SDL2。系统需要已有 X11 或 XWayland，以及 EGL / GLES 驱动。
功能范围和测试方法见 [Linux 宿主说明](../../src/platforms/WindEngine.Platforms.Linux/README.md)。

### 原生 Samsung Tizen TV 10（.NET 8 / OpenGL ES）

```sh
dotnet build samples/Hello/platforms/Hello.Tizen -c Release
```

使用 TizenFX/NUI 和系统 EGL/GLES，不附带原生库。TPK 签名、部署与能力清单见 [Tizen TV 宿主说明](../../src/platforms/WindEngine.Platforms.Tizen/README.md)。
