# WindEngine 控件实验室

控件实验室使用 WindEngine UI 呈现 Markdown 主页、分类目录、搜索、13 个交互演示、C# 用法和事件日志。所有平台共用 `src/UiGallery.Client/` 中的界面和演示，以及 `assets/` 中的资源清单。平台入口位于 `platforms/`，发布工具链见 [平台包与发布](../../docs/平台包与发布.md)。

[在线控件实验室](https://yingfengtingyu.github.io/WindEngine/) · [UI 文档](../../docs/wiki/输入界面与本地化.md)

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

打开 [本地预览](http://127.0.0.1:8765/)。默认图形后端为 WebGL，浏览器支持 WebGPU 时可用 `?backend=webgpu`。无片段或使用 `#home` 时打开主页，也可用 `#text` 或 `#markdown` 直达对应演示。

## Web 发布

Release 使用 Bootsharp NativeAOT-LLVM 生成 WebAssembly，并用 `wasm-opt` 优化。部署 `bin/Release/site` 整个目录。[发布工作流](../../.github/workflows/ui-gallery-pages.yml)在 `main` 更新时构建和部署 Release 站点，也可以手动触发。页面使用相对资源路径，支持 GitHub Pages 的 `/WindEngine/` 子路径。
