# WindEngine

WindEngine 是跨平台游戏引擎，支持 2D 绘制、UI、音频，以及静态和骨骼 3D 模型。核心包、OpenGL、Spine、Tracker 音乐、Cocos 粒子、模型库以及模组 SDK 和 Lua、JavaScript 后端均支持 .NET 8 和 .NET 10。平台按运行时分别构建，Switch、Vita、[PS4](src/platforms/WindEngine.Platforms.PS4.Homebrew) 和 visionOS 使用 .NET 11，Tizen TV 使用 .NET 8，BSD 和 Haiku 还提供经典 Mono 入口。各平台目标框架见[平台包与发布](docs/平台包与发布.md)。游戏逻辑可以在各平台共用，平台宿主负责窗口、输入和系统生命周期。包版本见 [Directory.Build.props](Directory.Build.props)。

`WindEngine.App.Application` 提供渲染、资源、字体、本地化、UI、输入、音频、光标和设置服务，宿主通过构造参数传入平台实现。游戏逻辑引用 `WindEngine` 和所需的功能包，入口项目引用对应的 `WindEngine.Platforms.*` 或 `WindEngine.Hosts.*`。

## 内容

- 基础绘制、矩阵贴图与文字、离屏目标、RenderEffect，以及各图形 API 后端；旧 FilterEffect 和内置 Spine 专用绘制已删除。
- 独立 SHA-256 bundle、类型化资源目录、依赖租约、分页图集和大图、音乐、Localization、生成的实例资源访问类。
- 引擎内置 Noto Sans CJK Regular TTC、Noto Color Emoji 和两份 Unifont 回退字体，地区字形共用 TTC。
- `animation/` 中的 `WindEngine.Animation.Spine` 动画包提供 two-color tint，并使用包内的 RenderEffect。
- `audio/` 中的 [WindEngine.Audio.Interactive](src/audio/WindEngine.Audio.Interactive/README.md) 提供事件音效、参数曲线、总线混音和同步音乐。[WindEngine.Audio.Tracker](src/audio/WindEngine.Audio.Tracker/README.md) 支持 MO3、XM、IT、MOD、S3M 和 MTM 音乐。两个包可以单独或一起使用。
- `particles/` 中的可选模块 `WindEngine.Particles.Cocos`：Cocos 3.6 粒子模拟、plist 构建插件和混合模式示例，见[接入说明](docs/Cocos粒子.md)。
- CoreCLR 打包器、动态构建插件和 MSBuild 增量构建。Windows、Linux、FreeBSD、OpenBSD、NetBSD 和 Haiku 桌面定向发布默认生成 `Game.content`，开发运行保留散包。`windpack stage <资源目录> <安装目录> startup` 仅复制启动内容和依赖，`full` 复制全量。原生端可用 `AssetDelivery.OpenAsync` 选择离线、按需下载或检查目录更新，预取完成后通过 `ResourceManager.MountAssetCatalog` 挂载该快照。有跨包引用时，先打开被引用的包，再通过 `importedPackages` 传入快照。启动和场景预取会同时准备所引用的资源及其依赖。[资源构建与发布开关](docs/资源构建.md)

## 开始使用

当前预览版为 `0.1.0-preview.10`。从 NuGet.org 安装时，勾选“包括预发行版”，或在项目目录运行 `dotnet add package WindEngine --version 0.1.0-preview.10`。请让平台包与构建工具使用相同版本。预览期内公共接口仍可能调整。

已有项目请先参阅[从 dev.100 升级到 dev.101](docs/升级到dev.101.md)。从 dev.102 到 dev.104，平台宿主的可选参数已改为属性初始化，资源目录改用只读集合，并补全了常用接口的可空标注。升级时请同步更新依赖引擎的模块并重编译。按构建机选择工具包及完整发布步骤见 [NuGet 发布检查](docs/NuGet发布检查.md)。

第一次接入请从 [WindEngine 开发指南](docs/开发指南.md) 开始。示例从空目录搭建一个可运行的窗口，随后接入资源包和 UI，并说明如何在各平台发布。

查找 NuGet 包、功能模块或代码入口，请参阅[包与源码索引](docs/wiki/包与源码索引.md)。

在项目教程里从零创建 2D 或 3D 游戏，查看平台发布步骤并操作引擎示例。 [在线教程](https://yingfengtingyu.github.io/WindEngine/) · [UiGallery 源码与运行方式](samples/UiGallery) · [Hello 示例](samples/Hello)

用 Slang 计算着色器生成动态等高线，在同一帧显示 GPU 输出。[计算着色器示例](samples/ComputeShader)

[发布到哔哩哔哩 Toy](docs/platforms/BilibiliToy.md) 时，入口项目引用 `WindEngine.Platforms.BilibiliToy`。平台包提供浏览器宿主和 Toy SDK 接口，Release 构建生成本地预览站点和上传用的 ZIP。

使用 .NET 10 或兼容的更新版本 SDK。完整解决方案需要 .NET 11 SDK，以及 libnx、Vita、OpenOrbis 等相应的工作负载。仓库不通过 `global.json` 固定 SDK，Windows 可使用已安装的 .NET 11 SDK。构建双目标库时会同时生成两个版本的程序集。平台工作负载及原生工具链按目标安装，Web 构建也需要配齐 .NET 10 的 WASM 工具链。

```powershell
dotnet run --project tests/WindEngine.Tests -p:NuGetAudit=false
# 同时选择原生平台与第三方宿主。两项都省略时构建默认集合。
./build/pack-local.ps1 -Platforms @('Windows','Linux','Web') -Hosts SDL2
./build/verify-package-versions.ps1
./build/verify-license-packages.ps1
./build/verify-packages.ps1
./build/verify-resource-pipeline.ps1
dotnet run --project samples/Hello/platforms/Hello.Windows -p:NuGetAudit=false -- Direct3D11 60
dotnet run --project samples/Hello/examples/Hello.Resources -p:NuGetAudit=false
```

构建 .NET 模组后端时，NuGet 会从 nuget.org 还原解释器 [ManagedILInterpreter 0.1.0](https://www.nuget.org/packages/ManagedILInterpreter/0.1.0)。

本地 feed 为 `artifacts/packages`；示例的 NuGet 源已配置。`NuGetAudit=false` 用于当前环境的离线式验证，不代表依赖安全审计。

`Hello.Windows` 和 `Hello.Resources` 是纯 NuGet 消费示例。其他示例使用仓库内的项目引用。示例应用通过各自的 Application.props 共用标题、包名和图标配置，见[应用元数据](docs/资源构建.md#应用元数据)。把示例用作自己的游戏入口时，将项目引用换成相应的 `PackageReference`，保留应用属性和图标源，引用同版本的 `WindEngine.Build` 并删除指向本仓库的手动 `.props/.targets` 导入。包会通过 `buildTransitive` 提供发布目标。

## 原生平台与第三方宿主

在 Avalonia 窗口中嵌入游戏可以使用 [WindEngine.Hosts.Avalonia](src/hosts/WindEngine.Hosts.Avalonia)。`WindEngineView` 通过 `OpenGlControlBase` 使用 OpenGL 或 OpenGL ES，支持多个独立视口。运行交互示例请用 `dotnet run --project samples/Hello/hosts/Hello.Avalonia`。

原生平台入口位于 [src/platforms](src/platforms)，使用 `WindEngine.Platforms.*`。桌面还可以选择 [SDL2](src/hosts/WindEngine.Hosts.SDL2) 和 [SDL3](src/hosts/WindEngine.Hosts.SDL3)。`WindEngine.Hosts.SDL3` 支持 Windows、macOS、Linux，自动引用独立图形库 [WindEngine.Graphics.SDLGPU](src/graphics/WindEngine.Graphics.SDLGPU)。详见 [SDL3 接入和发布](docs/platforms/桌面与UWP.md#sdl3)。

```powershell
dotnet run --project samples/Hello/hosts/Hello.SDL3 -- Auto 120 --msaa
./build/pack-local.ps1 -Hosts SDL3
```

从 dev.99 起，[Switch](docs/platforms/OpenHarmony与Switch.md#switch) 和 [PS Vita](docs/platforms/Vita.md) 的自制软件平台包分别使用 `WindEngine.Platforms.Switch.Homebrew` 和 `WindEngine.Platforms.Vita.Homebrew`。[PS4](src/platforms/WindEngine.Platforms.PS4.Homebrew) 也采用相同的后缀，包名为 `WindEngine.Platforms.PS4.Homebrew`。升级时同步修改 NuGet 引用和 C# 的 `using`。Deko3d、Gxm 和 Gnm 图形包名称不变。

从 dev.94 或更早版本迁移时，把 SDL 的 NuGet 引用和 `using` 改为 `WindEngine.Hosts.SDL2`。从 dev.96 起，NativeAOT 发布在有对应静态库时默认静态链接 SDL2。需要动态链接时设置 `WindEngineSdlStatic=false`。源码引用见 [Hello.SDL2](samples/Hello/hosts/Hello.SDL2/Hello.SDL2.csproj)。

实验性的 [Windows.Legacy](src/platforms/WindEngine.Platforms.Windows.Legacy/README.md) 面向 .NET Framework 3.5，使用 WinForms 窗口和 waveOut 音频，默认用 Direct3D9 绘图。也可选择 [Direct3D10 / 10.1](docs/wiki/图形后端.md#windenginegraphicsdirect3d10)、[桌面 OpenGL](docs/wiki/图形后端.md#windenginegraphicsopengl) 或仅限 x86 的 [Direct3D8 固定管线 2D](docs/wiki/图形后端.md#windenginegraphicsdirect3d8)。构建旧宿主时自动转换 Core、四个图形后端和依赖。可在 Windows 上运行 [x86 和 x64 窗口测试](tests/WindowsLegacySmoke/Test-Desktop.ps1)。

实验性的 [Windows Phone 7.1 宿主](src/platforms/WindEngine.Platforms.WP7/README.md) 从源码接入，自动引用 [WindEngine.Graphics.Xna](src/graphics/WindEngine.Graphics.Xna/README.md)。自有 XNA 4 Reach 宿主可以单独引用这个 `wp71` 图形包，包内包含转换后的核心库和运行依赖。构建图形包或 [WP7Smoke](tests/WP7Smoke) 需要手机 SDK 引用程序集和 ILBackport.Build。

Unity 和 Godot 的独立仓库各自维护宿主、示例、着色器和发布脚本。构建示例时，在同一父目录克隆 WindEngine 和所需的平台仓库。

- Unity Windows x64 Player。[WindEngine.Platforms.Unity](https://github.com/YingFengTingYu/WindEngine.Platforms.Unity)
- Godot .NET Windows x64 Player。[WindEngine.Platforms.Godot](https://github.com/YingFengTingYu/WindEngine.Platforms.Godot)

## 文档

- [运行时工具](docs/运行时工具.md) 介绍补间序列、关键帧曲线与路径、2D 遮罩、帧与资源诊断、资源下载计划和临时渲染目标池。
- [UI 控件树与布局](docs/UI控件树与布局.md) 介绍 dev.71 的命名空间、布局失效和坐标转换。
- [字体与文字排版](docs/字体与文字排版.md) 介绍 dev.70 的 API 迁移、布局复用、资源与图集生命周期。
- [引擎与资源边界](docs/引擎与资源边界.md)：Application、注入、资源生命周期、字体、可选模块。
- [AppLoop 与异步调用](docs/应用循环.md)：Core 队列、同步上下文、平台唤醒、取消和关闭规则。
- [资源构建](docs/资源构建.md)：清单、图集、Spine 构建插件、着色器、增量构建。
- [平台包与发布](docs/平台包与发布.md)：各平台的项目创建、发布和部署步骤。
- [玩家模组](docs/wiki/玩家模组.md)介绍如何在 NativeAOT 游戏中加载、组合和热换 Lua、JavaScript 与 .NET DLL 模组。[金币小游戏](samples/Hello/examples/Hello.Mod.Game/README.md)
- [代码约定](docs/代码约定.md)：命名、职责划分、静态状态和线程规则。

WindEngine 自有代码采用 [MIT 许可](LICENSE)。Spine 运行时保留 [Esoteric Software 的独立许可](src/animation/WindEngine.Animation.Spine/LICENSE)，Spine 构建插件不包含该运行时。各包的第三方声明见[许可证清单](licenses/README.md)，原生工具可按[构建说明](build/native/README.md)从上游源码构建。
