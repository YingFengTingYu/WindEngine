## 从 Beacon 加一个平台入口

先用 [2D 练习](start-2d) 跑通 Windows 入口。`src/Beacon.Simulation` 存玩法规则，`src/Beacon.Client` 包含 `FirstGame`、绘制和界面，并引用根目录 `assets` 下的清单。把这两个项目留在 `src`，其他平台也可以使用同一份游戏代码。

原生平台入口放在 `platforms/Beacon.<平台>`，第三方宿主入口放在 `hosts/Beacon.<宿主>`。把窗口参数、应用标识、签名和权限放到入口里。从入口项目到客户端的相对路径是 `../../src/Beacon.Client/Beacon.Client.csproj`。根目录的 `Directory.Build.props` 提供 `WindEngineVersion`，`NuGet.Config` 提供包源。

## 加入入口项目

例如按照 [SDL2 步骤](platform-sdl2) 创建 `hosts/Beacon.SDL2/Beacon.SDL2.csproj` 后，在 Beacon 根目录执行以下命令。

```powershell
dotnet sln Beacon.slnx add hosts/Beacon.SDL2/Beacon.SDL2.csproj
dotnet add hosts/Beacon.SDL2/Beacon.SDL2.csproj reference src/Beacon.Client/Beacon.Client.csproj
```

如果入口的示例项目已经含有 `ProjectReference`，只需加入解决方案。下面各平台都从 `Beacon.Client.FirstGame` 启动 2D 练习，要改跑 3D 就在入口创建 `FirstScene`。

## 对照平台能力

| 平台 | 系统与构建基线 | 图形 API | 窗口或表面 | 交付 |
| --- | --- | --- | --- | --- |
| [Windows](platform-windows) | Windows 10，XP 5.1 用专门的 x86 兼容版 | D3D 9/11/12、GL、Vulkan | Win32 窗口 | EXE 与同目录文件 |
| [Linux 原生](platform-linux) | X11 或 Wayland，取决于系统库与驱动 | GLES、GL、Vulkan | 原生桌面窗口 | 发布目录和所需运行时 |
| [SDL2](platform-sdl2) | Windows 10，Linux 与 macOS 取决于 RID 和原生依赖 | GL、GLES、Vulkan | SDL2 桌面窗口 | 按系统和 RID 发布的目录 |
| [SDL3](platform-sdl3) | Windows、macOS 与 Linux | SDL GPU | SDL3 桌面窗口 | 保留动态库与转换依赖 |
| [UWP](platform-uwp) | Windows 10 2004（19041） | D3D 11/12 | CoreWindow | MSIX |
| [Android](platform-android) | Android 7.0（API 24） | GLES、Vulkan | Activity Surface | APK / AAB |
| [Web](platform-web) | WebGPU 示例基线为 Chrome 113、Firefox 141（Windows）或 Safari 26，详见本节 | WebGL、WebGPU | 浏览器 Canvas | 静态站点 |
| [iOS](platform-ios) | iOS／iPadOS 15.0 | Metal、GLES | UIKit 场景 | APP / IPA |
| [visionOS](platform-visionos) | Apple 芯片 Mac、visionOS SDK 与定制 .NET 11 工具链 | Metal | UIKit 窗口 | 模拟器或真机 ARM64 APP |
| [tvOS](platform-tvos) | tvOS 15.0 | Metal、GLES | 全屏 UIKit 场景 | APP / IPA |
| [Mac Catalyst](platform-maccatalyst) | Mac Catalyst 15.0（macOS 12） | Metal | UIKit 桌面窗口 | APP / PKG |
| [macOS](platform-macos) | macOS 12.0（项目部署目标） | Metal、GL | AppKit 窗口 | APP / PKG |
| [旧 iOS](platform-ios-legacy) | iOS 7.0 部署目标（`net11.0-ioslegacy`） | GLES | GLKView | ARMv7 / ARM64 APP、IPA |
| [OpenHarmony](platform-openharmony) | 5.0.1（API 13） | GLES、GL、Vulkan | XComponent | HAP |
| [Switch](platform-switch) | 最低真机固件待验证 | Deko3d、GL | libnx 全屏输出 | NRO / NSP |
| [Vita](platform-vita) | `net11.0-vita` | GXM | 主机 | VPK |

[更多桌面、电视与主机](platform-more)

## 按目标检查共享项目

从 Hello 或 Gallery 借用入口时，保留对 `Beacon.Client` 的项目引用。把引擎源码项目引用换成同版本平台包，去掉依赖仓库路径的手动 `Import`，由 NuGet 的 `buildTransitive` 导入目标。桌面发布需要合并 `Game.content` 时，入口也引用 `WindEngine.Build`。

- Apple 的 UIKit 入口要保留 delegate、场景清单和 `UIApplication.Main`。在 Xcode 里装好对应模拟器，让 `CreateApp` 创建 `FirstGame`。visionOS 的 `net11.0` 入口单独使用 `WindVisionOSPackage`。
- [FreeBSD](../../../../../src/platforms/WindEngine.Platforms.FreeBSD/README.md) 和 [Haiku](../../../../../src/platforms/WindEngine.Platforms.Haiku/README.md) 有各自的桌面宿主。先用对应 Hello 工程检查目标机的窗口、OpenGL 和音频环境。
- [NetBSD](../../../../../src/platforms/WindEngine.Platforms.NetBSD/README.md) 和 [OpenBSD](../../../../../src/platforms/WindEngine.Platforms.OpenBSD/README.md) 使用经典 Mono 与 .NET Standard 2.1。移植前对照 [Mono 构建说明](../../../../../docs/classic-mono.md) 检查共享项目和每个依赖的目标框架。
- [Tizen TV 10.0](../../../../../src/platforms/WindEngine.Platforms.Tizen/README.md) 使用电视提供的 .NET 8，入口目标为 `net8.0-tizen10.0`。要先让共享项目提供兼容目标。[Windows Phone 7.1](../../../../../src/platforms/WindEngine.Platforms.WP7/README.md) 是单独的实验性 XNA 移植，按其示例准备 SDK。

Unity、Godot 的 Windows x64 Player 适配在独立仓库里，按各自的宿主文档走。[Unity](https://github.com/YingFengTingYu/WindEngine.Platforms.Unity) · [Godot](https://github.com/YingFengTingYu/WindEngine.Platforms.Godot)

## 交付前检查

能启动某个图形 API，只说明基础设备可用。用了计算、MSAA、蒙皮或 RenderEffect 时，要在设备上检查这些能力。见[计算着色器](compute)和[图形后端](../../../../../docs/wiki/图形后端.md)。

发布后在目标机做一次干净安装。打开游戏，加载首场景，试输入、声音、前后台切换和存档读写。桌面交付整目录，移动端装实际签名包，Web 部署整个 `site` 目录。
