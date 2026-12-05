# WindEngine 控件实验室

这个 `browser-wasm` 示例使用公开的 WindEngine UI 控件。左侧目录支持按名称和类型过滤。预览画布显示实时控件，旁边提供 C# 用法和交互事件。URL 的片段可直接分享某组演示，例如 `#data` 或 `#media`。

[在线控件实验室](https://yingfengtingyu.github.io/WindEngine/) · [UI 文档](../../docs/wiki/输入界面与本地化.md)

## 在本地预览

在仓库根目录运行以下 PowerShell 命令。示例目标为 `net10.0`，下例使用 .NET 11 SDK。使用 .NET 10 SDK 时安装 `wasm-tools` 工作负载。

```powershell
dotnet workload install wasm-tools-net10
$galleryProject = 'samples/UiGallery.Web/UiGallery.Web.csproj'
dotnet restore $galleryProject -p:Configuration=Release --source https://api.nuget.org/v3/index.json
$wasmTools = dotnet msbuild $galleryProject -p:Configuration=Release -getProperty:EmscriptenUpstreamBinPath
$env:PATH = $wasmTools.Trim() + [IO.Path]::PathSeparator + $env:PATH
dotnet publish $galleryProject -c Release --no-restore
node tools/serve-web-sample.mjs samples/UiGallery.Web/bin/Release/site
```

打开 [本地预览](http://127.0.0.1:8765/)。默认图形后端为 WebGL，浏览器支持 WebGPU 时可用 `?backend=webgpu`。媒体演示通过 `wind.video` 资源目录读取仓库中的无声 MP4 测试片段，由 `ManagedVideoBackend` 解码并在引擎画布上呈现。

## 发布

GitHub Pages 采用 GitHub Actions 发布源。[发布工作流](../../.github/workflows/ui-gallery-pages.yml)在 `main` 更新时构建和部署 Release 站点。也可以手动触发工作流。页面使用相对资源路径，支持 GitHub Pages 的 `/WindEngine/` 子路径。
