# Windows、SDL3、SDL2 与 UWP

[平台目录与共享游戏项目](../平台包与发布.md)

以下命令在游戏根目录执行。示例使用 `Game.Core.GameApp`，各平台入口与该类库并列。

## Windows

### 最低版本

普通 .NET 10 桌面版从 Windows 10 起。Microsoft 当前支持的最低客户端版本是 Windows 10 1607 的 LTSC／企业版。系统能运行游戏后，仍要检查所选图形后端的驱动。Windows XP（5.1）走后面的 x86 NativeAOT 兼容构建。[.NET 10 的 Windows 支持列表](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows)

### 创建与发布

**创建。** 在 Windows 安装 .NET SDK。创建 `Game.Windows/Game.Windows.csproj`，使用 `net10.0-windows`、`OutputType=Exe`，引用 `WindEngine.Platforms.Windows`。使用 NativeAOT 时，构建机还需 Visual C++ 工具链和 Windows SDK。

将以下内容保存为 `Game.Windows/Program.cs`。`GetGameDataRoot` 返回 Windows 上的游戏数据目录，参数填自己的游戏名。

```csharp
using Game.Core;
using WindEngine;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows;

var storage = WindowsHost.GetGameDataRoot("Game");
using var host = new WindowsHost(
    new WindowOptions("Game", storage) { Width = 960, Height = 540, Backend = GraphicsBackend.Direct3D11 });
host.Run(services => new GameApp(services));
```

Win32 的各图形后端都支持在窗口所在屏幕进入无边框全屏。用 `WindowsHost.GetDisplays()` 枚举设备名、桌面坐标、像素尺寸和当前刷新率。初始化 `WindowOptions.StartupDisplayName` 可让窗口在指定屏幕的工作区居中，`StartFullScreen` 可让它直接全屏。运行中可用 `host.SetFullScreen(true, display.DeviceName)` 进入全屏或换屏，`host.SetFullScreen(false)` 恢复窗口。指定屏幕已断开时，宿主使用当前窗口最近的屏幕。

通过 `WindowOptions.Appearance` 设置原生标题栏，也可以在窗口线程上更新外观。下面的调用请求深色标题栏、圆角和 Mica 材质。

```csharp
host.SetWindowAppearance(new WindowsWindowAppearance
{
    Theme = WindowsTitleBarTheme.Dark,
    Corners = WindowsWindowCorners.Round,
    Backdrop = WindowsWindowBackdrop.Mica
});
```

`CaptionColor`、`TextColor` 和 `BorderColor` 接受引擎的 `Color`，使用 RGB 分量，默认交给系统配色。高对比度模式使用系统颜色。圆角与颜色需要 Windows 11 build 22000，Mica、Acrylic 和 Tabbed 背景需要 22621。材质的可见范围由系统合成和游戏的不透明绘制区域决定。旧系统使用该版本支持的样式。当前系统缺少所请求的属性或 DWM 调用失败时，`SetWindowAppearance` 返回 `false`。

**运行和发布。** 先运行窗口。发布命令任选一种，分别生成普通自包含版本和 NativeAOT 版本。

```powershell
dotnet run --project Game.Windows
dotnet publish Game.Windows -c Release -r win-x64 --self-contained true -o dist/windows-x64
dotnet publish Game.Windows -c Release -r win-x64 -p:PublishAot=true -o dist/windows-x64-aot
```

**部署。** 复制选中的发布目录，在目标电脑从该目录启动 `Game.Windows.exe`。同时交付目录内的依赖和资源。入口项目引用 `WindEngine.Build` 时，Windows 桌面定向发布默认将内容合并为 `Game.content`。使用散包时交付 `wind-assets/`。窗口启动但业务贴图或字体缺失时，先检查内容文件是否随 EXE 分发。需要切换设备架构时同步改 RID 和输出目录。

参考 [Windows 入口](../../samples/Hello/platforms/Hello.Windows/Program.cs)及 [.NET NativeAOT 工具链要求](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)。

### Windows XP 兼容版

XP 使用单独的 `win-x86` NativeAOT 产物，入口选择 `GraphicsBackend.Direct3D9`。客户端项目的通用 `net10.0` 目标可以沿用。在 Windows 入口项目加下面的配置。VC-LTL 负责旧系统的 C/C++ 运行库链接，YY-Thunks 为较新的 Win32 API 提供兼容入口。

```xml
<PropertyGroup Condition="'$(PublishAot)' == 'true' and '$(RuntimeIdentifier)' == 'win-x86'">
  <SupportedOSPlatformVersion>5.1</SupportedOSPlatformVersion>
</PropertyGroup>
<ItemGroup Condition="'$(PublishAot)' == 'true' and '$(RuntimeIdentifier)' == 'win-x86'">
  <PackageReference Include="VC-LTL" Version="5.3.1" />
  <PackageReference Include="YY-Thunks" Version="1.2.3" />
</ItemGroup>
```

同时从 [Hello.Windows.csproj](../../samples/Hello/platforms/Hello.Windows/Hello.Windows.csproj) 复制 `UseLegacyWindowsImports` 目标。它把 NativeAOT 的 `GetNamedPipeClientComputerNameW` 改为按需查找，避免 XP 启动时因找不到该导入而退出。然后单独发布 x86 版本。

```powershell
dotnet publish Game.Windows -c Release -r win-x86 -p:PublishAot=true -o dist/windows-xp
```

在目标 XP 机器上检查启动、D3D9、音频和资源。其他原生 DLL 也必须支持 XP。发布时把 `Game.content` 或对应的 `wind-assets/`、VC-LTL 和 YY-Thunks 的许可随程序分发。[VC-LTL](https://github.com/Chuyu-Team/VC-LTL5) · [YY-Thunks](https://github.com/Chuyu-Team/YY-Thunks)

## SDL3

在 Windows、macOS 或 Linux 上创建 `net10.0` 的可执行项目，引用 `WindEngine.Hosts.SDL3` 和自己的游戏类库。用 WindEngine.Build 生成应用信息和图标时，将 `WindEngineAppPlatform` 设为 `sdl3`。完整项目见 [Hello.SDL3](../../samples/Hello/hosts/Hello.SDL3)。

在主线程创建、运行和释放宿主。将下面的游戏类型换成项目里的 `Application` 子类。

```csharp
using WindEngine.Hosts.SDL3;

var options = SdlWindowOptions.ForGame("Game", "org.example.game");
using var host = new SdlHost(options);
host.Run(services => new Game.Core.GameApp(services));
```

`ForGame` 按应用标识选择用户数据和缓存目录。宿主提供高分屏、全屏、帧调度、键鼠、触控、手柄热插拔和振动、输入法、剪贴板、文件对话框、播放与录音、通知、辅助功能和语音。可设置 `EnableGravity` 启用设备上的加速度计。打包 macOS 应用并使用麦克风时，在 `Info.plist` 中提供 `NSMicrophoneUsageDescription`。

图形由独立的 [WindEngine.Graphics.SDLGPU](../wiki/图形后端.md#windenginegraphicssdlgpu) 提供。默认的 `GraphicsBackend.Auto` 和 `GraphicsBackend.SDLGPU` 都由 SDL 选择驱动。可用 `options with { Backend = GraphicsBackend.Vulkan }` 指定驱动，实际结果见 `host.GraphicsBackendName`。可用 `-p:WindEngineEffectTarget=sdlgpu` 为三种桌面驱动[离线构建 WindFX](../资源构建.md#sdl-gpu-离线着色器)，已有 Vulkan 变体仍可加载。

| 系统 | 可选驱动 | 示例发布 RID |
| --- | --- | --- |
| Windows | Direct3D12、Vulkan | `win-x64` |
| macOS | Metal | `osx-arm64`、`osx-x64` |
| Linux | Vulkan | `linux-x64`、`linux-arm64`（glibc） |

在仓库根目录可运行示例，第二个参数指定运行帧数。下面的发布命令在 Windows x64 上生成 NativeAOT 示例。

```powershell
dotnet run --project samples/Hello/hosts/Hello.SDL3 -- Auto 120 --msaa
dotnet publish samples/Hello/hosts/Hello.SDL3 -c Release -r win-x64 -o dist/win-x64
```

发布时分发完整目录，保留 SDL3 动态库、目标平台的着色器转换依赖和许可文件。Windows x64 跨编译到 Linux 的 NativeAOT 发布使用[发布 SDK](../../tools/WindEngine.Publish/README.md)，需要同时准备对应的 SDK 包源和目标架构的 SDL3 动态库。

## SDL2

### 最低版本

Windows 的常规入口从 Windows 10 起。macOS 上要同时满足 .NET、打包用的 SDL 库和所选图形后端的要求。可用 `vtool -show-build` 查看游戏和随包 dylib 的 `minos`，取其中较高的版本。

Linux 要看 libc 和 RID。仓库的 x64／ARM64 发布 SDK 以 glibc 2.27 或 musl 1.2.3 为链接基线。RISC-V64／LoongArch64 的 glibc 产物已检查到最高符号版本为 2.38。换一个 sysroot 自行编译时，按实际依赖填写版本。[SDL 原生库的构建基线](../../build/native/README.md) · [发布 SDK 和 RID](../../tools/WindEngine.Publish/README.md) · [.NET 10 支持的系统](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)

### 创建与发布

**创建。** 新建 `Game.SDL2`，用 `net10.0`、`OutputType=Exe`，引用 `WindEngine.Hosts.SDL2`。入口在 `Program.cs` 里创建窗口并将 Application 工厂交给 SDL。与 Win32 入口共用 `Game.Core`。

```csharp
using Game.Core;
using WindEngine;
using WindEngine.Graphics.Rendering;
using WindEngine.Hosts.SDL2;

var options = SdlWindowOptions.ForGame("Game", "example.game")
    with { Backend = GraphicsBackend.OpenGL };
using var host = new SdlHost(options);
host.Run(services => new GameApp(services));
```

**发布。** 开发机能提供 SDL 窗口和所选图形 API 时，先执行 `dotnet run --project Game.SDL2`。在有本机 NativeAOT 工具链的 Linux x64 上，可以这样发布 glibc 版本。

```sh
dotnet publish Game.SDL2 -c Release -r linux-x64 -p:PublishAot=true -o dist/linux-x64
```

NativeAOT 发布默认使用宿主包为目标 RID 内置的 SDL 2 静态库。如需动态库，设置 `-p:WindEngineSdlStatic=false`。发布时无需编译 SDL。可用 RID 和自备静态库参数见 [SDL 2 静态链接](../../build/native/README.md#sdl-2-静态链接nativeaot)。

在装有 Xcode 的 Mac 上发布时，Apple Silicon 使用 `osx-arm64`，Intel 使用 `osx-x64`。

```sh
dotnet publish Game.SDL2 -c Release -r osx-arm64 -p:PublishAot=true -p:WindEngineSdlStatic=true -o dist/osx-arm64
./dist/osx-arm64/Game.SDL2
```

在 Windows x64 上用 NuGet 版 SDL2 宿主包跨平台发布，包源需要提供对应的 Windows 发布 SDK。宿主包按 RID 选择 SDK，由 SDK 在内部构建中启用 NativeAOT。请将外层项目的 `PublishAot` 留空，避免提前加载本机编译器。下面分别生成 glibc x64 与 musl ARM64 版。

```powershell
dotnet publish Game.SDL2 -c Release -r linux-x64 -o dist/linux-x64
dotnet publish Game.SDL2 -c Release -r linux-musl-arm64 -o dist/linux-musl-arm64
```

适用的 Linux 架构有 `x64`、`arm64`、`riscv64`、`loongarch64`。采用 `linux-*` 的产物需要 glibc，采用 `linux-musl-*` 的产物需要 musl。社区架构首次还原还需要相应 .NET 端口的包。自备 Linux 交叉工具链时可用宿主包里的 `native/publish-linux.sh`。查看 [SDL2 脚本及其环境变量](../../src/hosts/WindEngine.Hosts.SDL2/native/publish-linux.sh)和[发布 SDK 的包源准备](../../tools/WindEngine.Publish/README.md#社区架构的首次还原)。

**部署。** 把完整发布目录复制到同架构、同 libc 的 Linux 系统，保留随目录发布的原生依赖及 `Game.content` 或 `wind-assets/`。在桌面会话中从目录内启动。例如发布 `linux-x64` 的游戏后执行：

```sh
cd dist/linux-x64
chmod +x Game.SDL2
./Game.SDL2
```

遇到程序存在却提示无法执行，先用 `file ./Game.SDL2` 检查架构，再用 `readelf -l ./Game.SDL2` 查看程序请求的动态加载器。可执行程序名称取自 `AssemblyName`，未指定时默认使用项目名。参考 [SDL2 示例入口](../../samples/Hello/hosts/Hello.SDL2/Program.cs)。

### 自备 Linux 交叉工具链

在 Linux 构建机上为社区架构发布时，可调用 SDL2 宿主包中的脚本。以下是 RISC-V64 的 glibc 目标。将路径替换为同一套工具链里的文件。

```sh
export WIND_LINUX_RUNTIME_PACK=/path/to/Microsoft.NETCore.App.Runtime.NativeAOT.linux-riscv64/10.0.9
export WIND_LINUX_ILC=/path/to/ilc/tools
export WIND_LINUX_CC=/path/to/riscv64-linux-gcc
export WIND_LINUX_AR=/path/to/riscv64-linux-ar
export WIND_LINUX_OBJCOPY=/path/to/riscv64-linux-objcopy
export WIND_LINUX_TARGET_LIBRARIES=/path/to/target-libs
bash /path/to/WindEngine.Hosts.SDL2/native/publish-linux.sh Game.SDL2/Game.SDL2.csproj linux-riscv64 dist/linux-riscv64
```

脚本默认向 GCC 查询 sysroot，也可显式设置 `WIND_LINUX_SYSROOT`。LoongArch64 如需自定义 linker shim，可指定 `WIND_LINUX_LINKER_PREFIX`。工具链版本和架构所需链接库见 [发布 SDK 说明](../../tools/WindEngine.Publish/README.md#linux)。

## UWP

### 最低版本

示例的包清单最低为 Windows 10 2004（build 19041），项目使用 build 26100 的 SDK 构建。游戏里用到较新的 Windows API 时，要检测能力或提高 `TargetDeviceFamily.MinVersion`。[示例的 MSIX 清单](../../samples/Hello/platforms/Hello.Uwp/Package.appxmanifest)

### 创建与发布

**创建。** 在 Windows 安装 .NET SDK、VC++ 工具链、带 `makeappx.exe` 和 `signtool.exe` 的 Windows SDK，以及 PowerShell 7。新建 `Game.Uwp`，用 `net10.0-windows10.0.26100.0`、`OutputType=WinExe`，引用 `WindEngine.Platforms.Uwp`。保留仓库示例里的 `PublishAot`、`DisableRuntimeMarshalling` 和 `CsWinRTAotOptimizerEnabled` 设置。以现有 MSIX 清单为模板，配置 `Identity`、`TargetDeviceFamily` 和 `Application`。`Executable` 应与产出的 EXE 名匹配。为 `WindUwpAssets` 提供清单引用的图标，例如 `Assets/Square44x44Logo.png`。

```csharp
using Game.Core;
using WindEngine.Platforms.Uwp;

static class Program
{
    [System.STAThread]
    static void Main() => UwpEntryPoint.Run(services => new GameApp(services));
}
```

**打包。** 项目中设置 `WindUwpPublish=true`、`SelfContained=true` 和 `WindUwpManifest`。

用正斜杠构造 `PublishDir`，末尾保留 `/`。默认输出路径末尾的反斜杠经过 Windows 命令行时会影响打包脚本接收后续参数。

```powershell
$publishDir = $PWD.Path.Replace('\', '/') + '/dist/uwp-app/'
dotnet msbuild Game.Uwp/Game.Uwp.csproj -restore -t:WindUwpPackage `
    -p:Configuration=Release -p:RuntimeIdentifier=win-x64 -p:SelfContained=true `
    -p:WindUwpPublish=true "-p:PublishDir=$publishDir" `
    "-p:WindUwpManifest=$PWD/Game.Uwp/Package.appxmanifest" `
    "-p:WindUwpAssets=$PWD/Game.Uwp/Assets" "-p:WindUwpOutput=$PWD/dist/Game.Uwp.msix"
```

**安装。** 输出为未签名 MSIX。测试证书的 Subject 要与清单里的 Publisher 一致，目标机要信任签名证书。以下命令在 Windows SDK 的 SignTool 可用时执行，`Game-signing.pfx` 换成自己的证书文件。安装后从开始菜单启动。

```powershell
signtool sign /fd SHA256 /f Game-signing.pfx dist/Game.Uwp.msix
Add-AppxPackage -Path dist/Game.Uwp.msix
```

商店发布使用商店分配的标识与分发流程。本地侧载遇到签名错误时，对照 Publisher 和证书信任链。参考 [UWP 项目](../../samples/Hello/platforms/Hello.Uwp/Hello.Uwp.csproj)、[清单样例](../../samples/Hello/platforms/Hello.Uwp/Package.appxmanifest)及 [MSIX 签名说明](https://learn.microsoft.com/windows/msix/package/signing-package-overview)。
