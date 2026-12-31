# WindEngine.Platforms.BilibiliToy

`WindEngine.Platforms.BilibiliToy` 将 .NET 游戏打包成可上传到[哔哩哔哩 Toy](https://www.bilibili.com/toy/publish) 的 ZIP。它自带浏览器宿主、Bootsharp 构建规则、[Toy SDK](https://www.bilibili.com/toy/publish/sdk) 接口和打包工具。已有 Web 版的游戏可以共用游戏类库，另建 Toy 入口项目。这个入口无需引用 `WindEngine.Platforms.Web`。

## 从空目录创建第一个 Toy

以下示例使用 .NET 11 SDK、.NET 10 运行时和 `wasm-tools-net10` 工作负载。Bootsharp 0.9.0 随包提供的 NativeAOT-LLVM 编译器适用于 **Windows x64 或 Linux x64** 构建机。其他主机需要另配兼容的编译器。浏览器需要支持 WebAssembly 和 WebGL 或 WebGPU。

将以下内容保存为 `HelloToy.csproj`。所有 WindEngine 包使用同一个版本。`WindEngine.Build` 在构建时处理资源。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
    <PublishTrimmed Condition="'$(Configuration)' == 'Release'">true</PublishTrimmed>
    <ImplicitUsings>enable</ImplicitUsings>
    <WindEngineVersion>0.1.0-preview.10</WindEngineVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine.Platforms.BilibiliToy" Version="$(WindEngineVersion)" />
    <PackageReference Include="WindEngine.Build" Version="$(WindEngineVersion)" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

同目录创建 `Program.cs`。平台包把 `BilibiliToyApplication` 编入入口程序集，`Run` 注册创建游戏的方法。第一个参数用于隔离游戏设置和资源缓存。请为每个游戏选用固定标识，以英文字母或数字开头，其余字符可用英文字母、数字、点、下划线和连字符。

```csharp
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.BilibiliToy;

BilibiliToyApplication.Run("org.example.hellotoy", host => new HelloToy(host),
    new BrowserHostOptions { LogicalWidth = 540, LogicalHeight = 960 });

sealed class HelloToy(AppHostServices host) : Application(host)
{
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(22, 29, 42));
        graphics.Color = new Color(255, 198, 77);
        graphics.FillRect(222, 432, 96, 96);
    }
}
```

在项目目录用 PowerShell 运行以下命令。已安装工作负载时跳过第一行。Release 构建需要用工作负载附带的 `wasm-opt` 优化程序，下面只调整当前终端的 PATH。

```powershell
dotnet workload install wasm-tools-net10
dotnet restore HelloToy.csproj -p:Configuration=Release
$wasmBin = dotnet msbuild HelloToy.csproj -p:Configuration=Release -getProperty:EmscriptenUpstreamBinPath
$env:PATH = $wasmBin.Trim() + [IO.Path]::PathSeparator + $env:PATH
wasm-opt --version
dotnet publish HelloToy.csproj -c Release
```

- 本地预览时，用静态 HTTP 服务打开 `bin/Release/site/`。例如，安装了 Python 3 时运行 `python -m http.server 8000 --bind 127.0.0.1 --directory bin/Release/site`，然后访问 `http://127.0.0.1:8000/`。深色画布中央应出现黄色方块。
- 上传作品时，在 [Toy 发布后台](https://www.bilibili.com/toy/publish) 选择 `bin/Release/HelloToy.zip`。直接上传生成的文件，保留 ZIP 根目录的 `index.html`。打包器会改写模块引用、压缩 WASM 并转换资源文件名，手动压缩预览目录会跳过这些步骤。
- 测试平台能力时，在发布后台核对访问者水印、可见范围和榜单配置。正式作品页与预览页的身份信息可能不同。若本地没有注入 `window.toy`，回环地址不会下载官方 SDK。可以用[本地模拟示例](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/Browser/BilibiliToy) 检查 C# 调用和返回值。

## 读取平台数据

游戏启动后，在应用工厂、`OnInitialize` 或按钮事件里调用 `BilibiliToyApplication.GetToyBridge()`。用 `IsSupported` 检查 SDK 方法名，例如 `getCloudStorage`。检测通过只表明容器提供该方法，实际调用仍可能因未登录、拒绝授权、限流或超时而失败。

下面的方法可放入 `HelloToy` 类中。读取时传入键名数组，返回的 JSON 对象把每个键映射到字符串值。写入时使用相同格式，例如 `await toy.SetCloudStorage("""{"level":"3"}""")`。作品应自行处理缺失的键、存档版本和冲突，读取失败时保留本地进度，避免把初始值覆盖到云端。

```csharp
static async Task<string> ReadLevelAsync()
{
    IToyBridge toy = BilibiliToyApplication.GetToyBridge();
    if (!await toy.IsSupported("getCloudStorage"))
        throw new NotSupportedException("当前容器不支持云存档。");

    return await toy.GetCloudStorage("""["level"]""");
}
```

[IToyBridge](https://github.com/YingFengTingYu/WindEngine/blob/main/src/platforms/WindEngine.Platforms.BilibiliToy/IToyBridge.cs) 的结构化参数和结果使用 JSON。以下几组方法有额外的调用约定。

- `IsFollowingAuthor()` 读取关注关系。只有平台明确返回关系时才得到布尔值。未登录、数据异常等情况会抛出异常。`IsCurrentUserAuthor()` 请求用户和作者资料，比较昵称，双方都提供头像时还会比对头像路径。这个结果只适合选择界面，涉及权益时需另行核验身份。
- `GetRankList`、`GetRankInfo` 和 `GetMyRank` 直接查询 SDK。页面端的 `toyClient.leaderboard(board, period, limit)` 会合并并发查询，并按榜位、周期和数量缓存成功结果 15 秒。通过该客户端提交或清除成绩后会清空缓存。
- `CheckInputSafety` 只有返回 `"ok"` 时才能展示用户输入。遇到 `"rejected"`、`"unavailable"` 或异常时应暂缓展示。
- 由玩家主动触发资料授权、成绩提交、分享、媒体保存或付费面板。摄像头、麦克风和容器事件可用页面端的 `toyClient` 调用，离开页面时释放媒体流和事件订阅。

## 自定义页面

不需要额外界面时可以直接使用默认页。自定义时，把下列内容保存为项目根目录的 `index.html`。在启动前需要调用 SDK 时，从 `./wind/wind-toy.mjs` 导入 `toyClient`。宿主优先使用 `window.toy`，必要时从 [B 站官方地址](https://s1.hdslb.com/bfs/seed/toy/app/sdk/toy-sdk.js) 加载 SDK。导入启动模块不会下载游戏程序，调用 `startBilibiliToy` 才会开始下载。

```html
<!doctype html>
<html lang="zh-CN">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<title>Hello Toy</title>
<style>
  html, body, canvas { margin: 0; width: 100%; height: 100%; }
  body { background: #161d2a; color: white; }
  canvas { display: block; touch-action: none; }
  #loading { position: fixed; left: 1em; top: var(--wind-safe-area-top, env(safe-area-inset-top, 0px)); }
</style>
<canvas tabindex="0" aria-label="游戏画面"></canvas>
<p id="loading" role="status">正在加载…</p>
<script type="module">
  const loading = document.querySelector('#loading');
  const stages = { runtime: '启动程序', graphics: '准备画布', assets: '加载资源', scene: '创建场景' };
  try {
    const { startBilibiliToy } = await import('./wind/wind-start.mjs');
    await startBilibiliToy({
      onDownload(received, total) {
        loading.textContent = '下载程序 ' + Math.floor(100 * received / total) + '%';
      },
      onStage(stage) { loading.textContent = stages[stage]; }
    });
    loading.hidden = true;
  } catch (error) {
    loading.textContent = '启动失败，请刷新后重试。';
    console.error(error);
  }
</script>
</html>
```

`onDownload` 只报告 ZIP 内 gzip 压缩的 WASM 字节进度。命中缓存时可能直接到 100%，本地预览站点使用原始 WASM，不触发这个回调。等启动 Promise 成功后再隐藏加载界面。

### 图形、安全区与资源

- 自动选择后端时默认先试 WebGL，设备或上下文不可用时尝试 WebGPU。已保存的 WebGPU 偏好会调换顺序。显式传入 `backend: 'webgl'` 或 `backend: 'webgpu'` 时只尝试指定后端。设备不支持 ASTC 时可用软件解码和纹理缓存。
- 宿主把容器安全区按 CSS 像素写到根元素的 `--wind-safe-area-top`、`--wind-safe-area-right`、`--wind-safe-area-bottom` 和 `--wind-safe-area-left` 四个变量。零值有效。页面可以像示例那样用 `env()` 回退。引擎会扣除画布外已经留出的空间。
- 若要为游戏绑定事件，传入同步回调 `configure({ bindings, host, memory, toy })`。在这里使用实际后端选定的 `host.canvas`，因为回退时可能更换画布。回调可以返回清理函数。`startBilibiliToy` 返回的 Promise 解析为释放函数，宿主也会在 `pagehide` 或容器关闭通知到达时释放。
- 预取某关资源可调用 `host.retainBundles("wind-assets/Game.catalog", ["level1"])`，请换成项目里的目录路径和 bundle 名。整份目录都需要时用 `host.retainCatalog(path)`。两者都返回租约。用 `lease.progress` 查进度，等待 `lease.ready` 后使用资源，结束时调用 `lease.release()`。多个租约共用同一下载，交接时先取得新租约，再释放旧租约。
- 打包器去除同一资源包内的重复长字节段。客户端恢复并校验资源，服务器支持 Range 时可续传部分资源包。下载程序、目录或资源时，连续 10 秒没有收到数据会中止该次请求并允许重试。浏览器禁用持久存储时仍可在内存中运行。

## 发布选项

| MSBuild 属性或项目项 | 用途 |
| --- | --- |
| `WindEngineBilibiliToyIndex` | 指定入口文件。未设置时先找项目根目录的 `index.html`，再用平台模板 |
| `WindEngineBilibiliToyFile` | 额外页面文件项。在 `ItemGroup` 中添加 `<WindEngineBilibiliToyFile Include="app.mjs;app.css" />` |
| `WindEngineBilibiliToySiteDirectory` | 预览站点目录，默认 `bin/Release/site/` |
| `WindEngineBilibiliToyCreateZip` | Release 默认生成 ZIP。设为 `false` 时仅生成站点 |
| `WindEngineBilibiliToyZip` | ZIP 输出路径，默认 `bin/Release/项目名.zip` |
| `WindEngineBilibiliToyEsbuild` | 可选的原生 esbuild 可执行文件绝对路径。仅对 ZIP 合并 Bootsharp 和宿主模块。工作线程与 SDK 入口保持独立 |
| `WindEngineBilibiliToyPackageFile` | 打包前的站点相对路径清单。若用 `BeforeTargets="WindEnginePackageBilibiliToy"` 替换资源，请同步更新清单和资源目录 |

ZIP 仅收录清单中的文件。打包器将 `.mjs` 及其相对引用改为 `.js`，用 `.bin` 传输资源和压缩后的 WASM。启用 esbuild 时，页面请从 `./wind/wind-start.mjs` 和 `./wind/wind-toy.mjs` 导入公开入口，其他模块可能会被合并。浏览器优先使用原生解压，缺少该能力时按需加载随包的 tiny-inflate。

打包器要求 ZIP 和解压后的内容分别小于 50,000,000 字节，`index.html` 至多 1 MiB，文件至多 2,000 个。检查失败会保留上一次成功生成的 ZIP。请先确认本次发布成功，再上传输出文件。
