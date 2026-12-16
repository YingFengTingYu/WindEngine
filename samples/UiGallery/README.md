# WindEngine 项目教程

从「快速开始」了解 WindEngine、配置 SDK，再从空目录建一个 2D 或 3D 游戏。「平台与发布」列出各平台的图形 API、窗口和发布步骤。平时可按图形、动画、粒子特效、UI、资源、本地化、输入、音频、视频和系统查阅。

交互预览和可复制的代码放在课程小节里。「图形 → 2D 绘制」为每个绘制示例提供独立的预览和参数。「DrawingContext API 索引」也列出了状态查询、重载和上下文管理。找界面控件时打开「UI → 控件与服务索引」，或按布局、按钮、文字、列表、弹层等小节浏览。

[在线教程](https://yingfengtingyu.github.io/WindEngine/) · [从空目录开始的代码](starter) · [平台包与发布](../../docs/平台包与发布.md)

2D 和 3D 共用 Beacon 起步项目。根目录放解决方案、包源和构建配置，`src` 放 Simulation 与 Client，`platforms` 放入口，`assets` 放资源及构建清单。

课程正文在 `src/UiGallery.Client/Lessons/`，平台课复用仓库的 `docs/platforms/`，另有 Linux 原生桌面的独立练习。资源分基础图文、媒体、模型和 Spine 四份 catalog。音频和视频分别打成 bundle，音效和音乐由试听按钮启动。

## 跟着课程练习

- 先看[环境准备](src/UiGallery.Client/Lessons/development.md)，再在 Gallery 打开 `start-2d`。完整起步项目已经包含两个场景，默认进入 2D。用 `dotnet run --project platforms/Beacon.Windows -- --3d` 切到 3D。
- 在 `ui` 把计数面板加到 `FirstGame`，再到 `editing` 试数字框与滑块联动。`input` 可以比较宿主像素和逻辑坐标，`ui-lifecycle` 介绍焦点和命中坐标。
- 在 `resources` 给原清单添加 PNG，保留 `Controls`。接着到 `drawing-2d` 旋转图片，在 `render-target` 试离屏绘制。
- 在 `platforms` 查看入口目标框架和交付方式。`platform-linux` 介绍 X11 和 Wayland，`platform-visionos` 介绍定制的 .NET 11 NativeAOT 入口。

源码 Markdown 内的 `<!-- preview -->`、`<!-- code: ... -->` 和 `<!-- graphics: ... -->` 由 Gallery 在运行时展开。修改教程后重新构建 Gallery，按课程 ID 打开核对代码框和交互预览。复制到仓库外使用时，`starter/Directory.Build.props` 的包版本要和包源对应。仓库升级后可在仓库根目录用以下命令检查是否同步。

```powershell
$engine = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
$starter = [xml](Get-Content samples/UiGallery/starter/Directory.Build.props -Raw)
if ($starter.Project.PropertyGroup.WindEngineVersion.InnerText -ne $engine) {
    throw "Beacon 使用的包版本与仓库不同，请对照包源更新。"
}
```

## Windows 开发运行

```powershell
dotnet run --project samples/UiGallery/platforms/UiGallery.Windows -- Direct3D11 0 home
dotnet run --project samples/UiGallery/platforms/UiGallery.Windows -- Direct3D11 0 compute
dotnet run --project samples/UiGallery/hosts/UiGallery.SDL2 -- OpenGL 0 platform-sdl2
```

参数依次是图形后端、帧数和课程 ID。帧数用 `0` 时可持续操作。可用 `start-2d`、`start-3d`、`models`、`audio` 等 ID 直达课程。

## Spine 预览

Gallery 的发布版默认启用 Spine，并包含 `licenses/Spine/LICENSE`。集成 `WindEngine.Animation.Spine` 需要购买适用的 Spine Editor 许可。取得许可后，可以用下列命令运行带 Spine 的调试版。需要发布不含 Spine 的版本时，使用 `-p:WindGallerySpine=false`，并输出到一个新的发布目录。[官方购买页（中文）](https://zh.esotericsoftware.com/spine-purchase) · [许可协议](https://esotericsoftware.com/spine-editor-license)

```powershell
dotnet run --project samples/UiGallery/platforms/UiGallery.Windows -p:WindGallerySpine=true -- Direct3D11 0 spine
```

## Windows Native AOT

在仓库根目录运行。

```powershell
$galleryProject = 'samples/UiGallery/platforms/UiGallery.Windows'
dotnet publish $galleryProject -c Release -r win-x64 -o artifacts/ui-gallery/win-x64
& ./artifacts/ui-gallery/win-x64/UiGallery.Windows.exe
```

也可传入 `Direct3D11 60 media`，在 Direct3D11 上打开媒体演示并在绘制 60 帧后退出。

## Web 预览

在仓库根目录运行以下 PowerShell 命令。示例目标为 `net10.0`，下例使用 .NET 11 SDK。使用 .NET 10 SDK 时安装 `wasm-tools` 工作负载。

```powershell
dotnet workload install wasm-tools-net10
$galleryProject = 'samples/UiGallery/platforms/UiGallery.Web/UiGallery.Web.csproj'
dotnet restore $galleryProject -p:Configuration=Release --source https://api.nuget.org/v3/index.json
$wasmTools = dotnet msbuild $galleryProject -p:Configuration=Release -getProperty:EmscriptenUpstreamBinPath
$env:PATH = $wasmTools.Trim() + [IO.Path]::PathSeparator + $env:PATH
dotnet publish $galleryProject -c Release --no-restore
node tools/serve-web-sample.mjs samples/UiGallery/platforms/UiGallery.Web/bin/Release/site
```

打开 [本地预览](http://127.0.0.1:8765/)。Gallery 优先使用 WebGPU，可用 `#compute` 打开计算示例。浏览器没有 WebGPU 时会使用 WebGL，也可以在地址中加 `?backend=webgl` 手动切换。用 `#platform-android` 或 `#audio` 可直达课程。

## Web 发布

Release 使用 Bootsharp NativeAOT-LLVM 生成 WebAssembly，并用 `wasm-opt` 优化。部署 `bin/Release/site` 整个目录。[发布工作流](../../.github/workflows/ui-gallery-pages.yml)在 `main` 更新时构建和部署 Release 站点，也可以手动触发。页面使用相对资源路径，支持 GitHub Pages 的 `/WindEngine/` 子路径。
