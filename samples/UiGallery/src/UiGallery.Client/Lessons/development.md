## 检查 SDK

安装 .NET 10 或能构建 `net10.0` 的更新 SDK。运行 `dotnet --list-sdks` 查看安装版本，再用 `dotnet --list-runtimes` 确认有适用于桌面开发的 .NET 10 运行时。先按目标平台安装工作负载，然后再建入口项目。可以先用 Windows 或 SDL 验证游戏逻辑。

要开发 Web，使用与 SDK 匹配的 WASM 工具链。Android 还需要 JDK、Android SDK 和适用的 .NET 工作负载。Apple 平台要用匹配的 macOS、Xcode 和 Apple 工作负载。各平台页面给出了安装命令与发布依赖。 [平台与发布](platforms)

## 让项目找到 WindEngine

有引擎源码时，从仓库根目录运行 `./build/pack-local.ps1 -Platforms @('Windows')`。在 `artifacts/packages` 查看本地 NuGet 包及版本，并在自己的 `NuGet.Config` 中配置这个目录。使用团队包源时，填团队给你的源地址即可。项目引用的 WindEngine 运行时与构建工具应选同一版。

开发机没有 PowerShell 构建条件时，可用已有 NuGet 包，或在仓库里运行支持该平台的源码示例。Windows 可用 `dotnet run --project samples/UiGallery/platforms/UiGallery.Windows` 先验证宿主、字体和绘制。

## 从解决方案根目录工作

后面的 Beacon 练习沿用 MoleWorld 的目录。SDK 和包版本放在 `Directory.Build.props`，包地址放在 `NuGet.Config`。在根目录跑 `dotnet restore Beacon.slnx`，用 `dotnet run --project platforms/Beacon.Windows` 启动 Windows 入口。

## 第一次启动时先看这三处

1. `dotnet --info` 是否列出了预期 SDK 和工作负载。
2. `dotnet restore` 能否找到与项目匹配的 WindEngine 包。
3. `dotnet run` 能否打开窗口或页面。宿主初始化报错时，看日志里选中的图形 API 和原生库路径。

[你的第一个 2D 游戏](start-2d) · [你的第一个 3D 游戏](start-3d)
