# WindEngine.Platforms.BilibiliToy

将 .NET 游戏发布为可直接上传到[哔哩哔哩 Toy](https://www.bilibili.com/toy/publish) 的 ZIP。平台包独立维护浏览器宿主、Bootsharp 构建规则、图形与输入、资源加载、[Toy SDK](https://www.bilibili.com/toy/publish/sdk) 适配和上传打包工具。项目无需引用 `WindEngine.Platforms.Web`。两个宿主各有一份实现，修改浏览器公共逻辑时需分别检查。

## 快速接入

在安装 .NET 11 SDK 和 `wasm-tools-net10` 工作负载的环境中，新建可执行项目。也可使用具备 .NET 10 WASM 工具链的兼容 SDK。将 `WindEngineVersion` 设为 NuGet 源中所有 WindEngine 包的同一版本。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
    <WindEngineAppPlatform>bilibilitoy</WindEngineAppPlatform>
    <BootsharpName>mygame</BootsharpName>
    <InvariantGlobalization>true</InvariantGlobalization>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine.Platforms.BilibiliToy" Version="$(WindEngineVersion)" />
    <PackageReference Include="WindEngine.Build" Version="$(WindEngineVersion)" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

`BilibiliToyApplication` 由 NuGet 导入的源文件编入入口程序集。将下面的 `MyGame` 换成自己的 `Application` 实现。游戏标识决定设置及缓存的命名空间。

```csharp
using WindEngine.Platforms.BilibiliToy;

BilibiliToyApplication.Run("org.example.mygame", host => new MyGame(host),
    new BrowserHostOptions { LogicalWidth = 540, LogicalHeight = 960 });
```

发布前确保匹配的 `wasm-opt` 在 PATH 中。使用 `dotnet publish -c Release` 生成 Bootsharp NativeAOT-LLVM 站点和上传包。源码仓库里的 `tests/Browser/BilibiliToy` 是从本地 NuGet 源构建的最小应用，包含从 C# 异步调用 SDK 的例子。

| MSBuild 配置 | 用途 |
| --- | --- |
| `WindEngineBilibiliToyIndex` | 自定义入口。优先使用项目中的 `index.html`，否则使用平台模板 |
| `WindEngineBilibiliToyFile` | 额外的页面文件项，例如 `<WindEngineBilibiliToyFile Include="app.mjs;app.css" />` |
| `WindEngineBilibiliToySiteDirectory` | 预览站点，默认 `bin/Release/site/` |
| `WindEngineBilibiliToyEsbuild` | 可选原生 esbuild 可执行文件的绝对路径。仅在 ZIP 中将 Bootsharp 和浏览器宿主分别打成一个模块，未指定时保留原模块。工作线程和 SDK 入口仍独立发布 |
| `WindEngineBilibiliToyCreateZip` | Release 默认开启，可设为 `false` 仅构建站点 |
| `WindEngineBilibiliToyZip` | 默认 `bin/Release/项目名.zip` |
| `WindEngineBilibiliToyPackageFile` | 实际进入 ZIP 的相对路径清单。若在 `BeforeTargets="WindEnginePackageBilibiliToy"` 中改名或替换资源，请同步更新清单和资源目录 |

## 在页面和游戏里调用 Toy

入口模块从站点中的 `./wind/wind-start.mjs` 导入 `startBilibiliToy`。平台在容器中使用 `window.toy`，必要时加载固定的官方脚本 `https://s1.hdslb.com/bfs/seed/toy/app/sdk/toy-sdk.js`。可从 `./wind/wind-toy.mjs` 导入同一个 `toyClient`，在启动前按作品规则检查关系。只有调用启动函数才会请求 WASM 和资源。

```js
import { startBilibiliToy } from './wind/wind-start.mjs';

const dispose = await startBilibiliToy({
    canvas: document.querySelector('canvas'),
    onDownload(received, total) {
        document.querySelector('progress').value = received / total;
    },
    configure({ bindings, host, memory, toy }) {
        // 在这里接好游戏导出的回调。host.canvas 是选定后端后的画布。
        return () => { /* 释放游戏自己订阅的事件与资源租约 */ };
    }
});
```

从应用工厂、初始化方法或按钮事件里调用 `BilibiliToyApplication.GetToyBridge()` 获得 `IToyBridge`。先用 `await toy.IsSupported("getAuthorRelation")` 探测对应 SDK 方法。结构化参数和返回值使用 SDK 规定的 JSON，简单结果使用异步的布尔值、整数或字符串。调用方应处理不支持、未登录、取消授权、限流和超时。

- 关系和身份包括关注状态、用户与作者资料、身份令牌、视频、年度报告、圈子与充电状态。仅在明确的用户操作中请求资料授权、分享、保存媒体或打开付费面板。`IsCurrentUserAuthor()` 只比对实时资料，用于界面分流。需要可靠权限的功能应通过服务端核验身份。
- 云存档与共享存储提供读取、写入和删除。作品自行管理键名、版本、冲突和离线策略。排行榜提供提交、查询和清除，按榜单与周期缓存请求。提交应由玩家明确触发。
- 其余接口涵盖分享和二维码、站内跳转、相册、容器、播放器、内容安全和 AI。只有输入检查明确通过才展示用户文本。麦克风、摄像头及容器事件可通过页面端 `toyClient` 使用。订阅返回释放函数。
- 访问者水印、可见范围和榜单配置由发布后台管理。上传前检查平台配置及实际客户端支持。

## 浏览器与下载策略

- 自动模式默认先 WebGL，再 WebGPU，保留有效的 WebGPU 偏好。显式指定只尝试该后端。设备不支持 ASTC 时沿用引擎的软件解码和纹理缓存。
- 容器安全区按 CSS 像素写入 `--wind-safe-area-top` 等四个变量。零值有效，缺少容器数据时回退到 CSS `env()`。画布已留出的空间会从引擎内边距扣除。页面关闭和 `pagehide` 均释放宿主。
- ZIP 只收集发布清单中的文件。模块及相对引用转换为 `.js`，资源以 `.bin` 传输。压缩前后均须小于 50,000,000 字节，入口最多 1 MiB，总数最多 2,000 个文件。检验失败会保留此前成功生成的 ZIP。
- WASM 按内容寻址，以 gzip 存放并在本地校验和解压。先用浏览器原生解压，旧环境按需加载随包的 tiny-inflate。下载时并行读取资源目录。`onDownload` 只统计 ZIP 中压缩后的 WASM 传输量。
- 启用 esbuild 时请使用平台入口 `wind-start.mjs` 与 `wind-toy.mjs`，避免直接导入宿主内部文件。构建机使用 esbuild 0.25.12 验证过。编译器只参与打包，玩家无需安装。
- `startBilibiliToy` 的 `onStage` 回调区分 `runtime`、`graphics`、`assets` 和 `scene`。程序、目录和资源请求在连续 10 秒收不到数据时中止该次传输并允许重试。主动释放资源租约时直接取消。
- 资源包内相同的长字节段只传一次。客户端恢复原始数据并校验内容哈希，支持部分下载续传。禁用浏览器存储时仍可在内存中运行。
- `host.retainBundles(path, names)` 可按关卡准备资源。只有整个目录都需要时才调用 `host.retainCatalog(path)`。两者都返回带有 `ready`、`progress`、`release()` 的租约，重复引用共用同一下载。建议先取得实际关卡租约再释放预取租约，遵守用户的省流设置。
