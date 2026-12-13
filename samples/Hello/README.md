# Hello

`platforms/` 放各平台入口，`src/Hello.Client/` 放共用的 Application 和循环探针，`assets/` 放资源清单及字体样式。资源构建、热更新、粒子和模组等专项示例在 `examples/`。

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
