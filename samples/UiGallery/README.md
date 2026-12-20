# WindEngine 项目教程

首页的「运行 2D 示例」可以直接操作 Beacon。想从空目录创建游戏，按「快速开始」的顺序配置环境、搭建 2D 和 3D 场景，再试游戏循环和视口适配。想查某项能力，在目录里搜索课程名、API、课程 ID 或正文关键词。窄屏点击右上角「目录」。

点「只看演示」筛出可以动手的课。先操作预览，再点「看讲解」或直接展开下方的步骤和源码。「重置演示」可以重新开始。部分 UI 控件示例使用固定大小的画布，在窄屏上可以水平滚动。

- 「图形 → 2D 绘制」用下拉框切换示例，参数、预览和源码一起切换。讲解里的演示按钮也能跳到对应示例。
- 「图形 → 渲染管线」可以查看当前设备能力、对比抗锯齿效果、观察 WindFX 的多个输出。支持情况取决于宿主和图形后端。
- 「输入」「资源与语言」「音视频」「系统」可以试菜单拦截、资源租约、空间音效和异步取消。部署步骤、API 索引和模组接入保留为分步指南。

[在线教程](https://yingfengtingyu.github.io/WindEngine/) · [从空目录开始的代码](starter) · [平台包与发布](../../docs/平台包与发布.md)

2D 和 3D 共用 Beacon 起步项目。根目录放解决方案、包源和构建配置，`src` 放 Simulation 与 Client，`platforms` 放入口，`assets` 放资源及构建清单。

课程正文在 `src/UiGallery.Client/Lessons/`，平台课复用仓库的 `docs/platforms/`，另有 Linux 原生桌面的独立练习。资源分基础图文、媒体、模型和 Spine 四份 catalog。音频和视频分别打成 bundle，音效和音乐由试听按钮启动。

## 跟着课程练习

- 先看[环境准备](src/UiGallery.Client/Lessons/development.md)，再在 Gallery 打开 `start-2d`。完整起步项目已经包含两个场景，默认进入 2D。用 `dotnet run --project platforms/Beacon.Windows -- --3d` 切到 3D。
- 在 `ui` 把计数面板加到 `FirstGame`，再到 `editing` 试数字框与滑块联动。`input` 可以比较宿主像素和逻辑坐标，`ui-lifecycle` 介绍焦点和命中坐标。
- 在 `resources` 给原清单添加 PNG，保留 `Controls`。接着到 `drawing-2d` 旋转图片，在 `render-target` 试离屏绘制。
- 在 `platforms` 查看入口目标框架和交付方式。`platform-linux` 介绍 X11 和 Wayland，`platform-visionos` 介绍定制的 .NET 11 NativeAOT 入口。

## 维护课程

在 `GalleryLesson.cs` 或 `GalleryCatalog.cs` 注册课程，在 `GalleryDemos` 中接入预览。每课只在顶部创建一个预览，Markdown 里的 `<!-- preview -->` 保留为内容分隔标记。`LessonSections` 按二级和三级标题拆分步骤，首次展开时再排版正文。`<!-- code: ... -->` 指定可复制的源码，`<!-- graphics: ... -->` 指定可跳转的绘制示例。

在仓库根目录运行巡检。所有平台都检查目录、章节和代码引用。Windows 另用 Direct3D 11 软件渲染遍历课程、切换绘制示例，检查窄屏布局、交互和资源释放。音频测试读取混音数据，不使用扬声器。省略最后的目录参数可跳过 PNG 导出。

```powershell
dotnet run --project tests/UiGallerySmoke -c Release -- artifacts/gallery-check
```

复制到仓库外使用时，`starter/Directory.Build.props` 的包版本要和包源对应。仓库升级后可在仓库根目录用以下命令检查是否同步。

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
