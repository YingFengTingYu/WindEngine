# Android 与 Web

[平台目录与共享游戏项目](../平台包与发布.md) · [资源构建](../资源构建.md)

## Android

### 最低版本

WindEngine 的 Android 项目从 Android 7.0（API 24）起。`SupportedOSPlatformVersion` 决定能装到哪些设备，应用商店要求的目标 API 单独设置。Vulkan 还要查设备和驱动，GLES 可以作为兼容后端。

### 创建与发布

**准备和创建。** 安装与 .NET SDK 匹配的 Android 工作负载、JDK、Android SDK 和 platform-tools。用 `dotnet workload install android` 安装 .NET 工作负载，用 `adb devices` 确认模拟器或开启 USB 调试的设备可用。

创建 `Game.Android/Game.Android.csproj`，用 `net10.0-android`、`OutputType=Exe`，引用 `WindEngine.Platforms.Android` 和共享游戏项目。设置 `ApplicationId`、`ApplicationTitle`、`ApplicationVersion`、`ApplicationDisplayVersion` 及 `SupportedOSPlatformVersion`。仓库示例的最低 API 是 24。权限和其他 Android 清单项由游戏项目声明。

在 `MainActivity.cs` 中从 `EngineActivity` 派生，在 `CreateApp` 中返回游戏实例。正式窗口的主题、横竖屏和配置变更处理可以参照仓库示例。

```csharp
using Android.App;
using Game.Core;
using WindEngine;
using WindEngine.App;
using WindEngine.Platforms.Android;

[Activity(Label = "Game", MainLauncher = true, Exported = true)]
public sealed class MainActivity : EngineActivity
{
    protected override WindEngine.App.Application CreateApp(AppHostServices services) => new GameApp(services);
}
```

参考 [活动入口](../../samples/Hello/platforms/Hello.Android/MainActivity.cs)、[项目属性](../../samples/Hello/platforms/Hello.Android/Hello.Android.csproj)与 [.NET Android 工具链安装说明](https://learn.microsoft.com/dotnet/android/getting-started/installation/net-android)。

**发布 APK。** 下例在游戏根目录执行，面向 ARM64 真机。需要安装到 x64 模拟器时发布 `android-x64`，并检查模拟器配置的 CPU 架构。先用普通 Android 运行时跑通安装。仓库样例的 Release 默认开启 NativeAOT，所以命令显式设置 `PublishAot=false`。单独验证 NativeAOT 时，还需为目标 ABI 配置 Android NDK 和链接器。

```sh
dotnet publish Game.Android/Game.Android.csproj -c Release -r android-arm64 -p:PublishAot=false -p:AndroidPackageFormats=apk -o dist/android-apk
adb devices
adb install -r dist/android-apk/com.example.game-Signed.apk
```

将 APK 路径换成实际生成的已签名文件。包名取自 `ApplicationId`。安装后从设备启动器打开应用。覆盖安装时，已有应用必须与新 APK 使用同一签名。设备黑屏或启动退出时可用 `adb logcat` 看初始化错误。资源目录与 bundle 已打入 APK，从设备外部无需再复制对应文件。参考 [ADB 安装命令](https://developer.android.com/tools/adb#installapp)。

**发布 AAB。** 将 `AndroidPackageFormats` 改为 `aab`，在发布环境启用 `AndroidKeyStore=true`，设置 `AndroidSigningKeyStore`、`AndroidSigningKeyAlias` 以及相应的密码属性。保管签名材料并通过构建环境注入。输出 AAB 后用发布渠道的测试轨道分发。下例只包含 ARM64。支持其他架构时，发布前用对应设备或模拟器确认启动和资源加载。

```sh
dotnet publish Game.Android/Game.Android.csproj -c Release -r android-arm64 -p:PublishAot=false -p:AndroidPackageFormats=aab -o dist/android-aab
```

参考 [签名属性](https://learn.microsoft.com/dotnet/android/building-apps/build-properties#androidkeystore)及 [Android 发布签名](https://developer.android.com/studio/publish/app-signing)。

## Web

### 最低版本

默认 WebGPU 路径可从 Chrome 113（Windows、macOS、ChromeOS）、Chrome 121（支持的 Android 设备）、Firefox 141（Windows）或 Safari 26（支持 WebGPU 的 Apple 系统）开始检查。需要 HTTPS 或 localhost，以及可用的 GPU 适配器。Linux 等系统请按浏览器的支持表核对。浏览器没有 WebGPU 时，Gallery 会选 WebGL。也可以用 `?backend=webgl` 从地址栏切换。WebGL 路径需要浏览器同时支持 WebAssembly 和可用的 WebGL 上下文。[Chrome](https://developer.chrome.com/docs/web-platform/webgpu/troubleshooting-tips) · [Firefox](https://developer.mozilla.org/docs/Mozilla/Firefox/Releases/141) · [Safari](https://webkit.org/blog/17333/webkit-features-in-safari-26-0/#webgpu)

### 创建与发布

### 创建入口

创建普通的 .NET 控制台项目，面向 `net10.0` 和 `browser-wasm`。将下面的 `WINDENGINE_VERSION` 换成包源中的引擎版本。项目声明 Release 裁剪，使首次还原就能取得链接器。Web 平台包负责还原 Bootsharp、生成互操作绑定，并提供默认页面、JavaScript 和音频工作线程。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <RuntimeIdentifier>browser-wasm</RuntimeIdentifier>
    <PublishTrimmed Condition="'$(Configuration)' == 'Release'">true</PublishTrimmed>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Game.Core/Game.Core.csproj" />
    <PackageReference Include="WindEngine.Platforms.Web" Version="WINDENGINE_VERSION" />
  </ItemGroup>
</Project>
```

在 `Program.cs` 中设置游戏的存储 ID 和创建方法。同一游戏升级时沿用原 ID，浏览器才能找到玩家已有的设置和缓存。ID 可用字母、数字、点、下划线和连字符，首字符用字母或数字。

```csharp
using Game.Core;
using WindEngine.Platforms.Web;

BrowserApplication.Run("com.example.game", services => new GameApp(services),
    new BrowserHostOptions { LogicalWidth = 960, LogicalHeight = 540 });
```

### 发布 NativeAOT

在 Windows x64 或 Linux x64 构建。使用 .NET 11 SDK 构建此 `net10.0` 项目时安装 `wasm-tools-net10`，使用 .NET 10 SDK 时安装 `wasm-tools`。Release 由 Bootsharp 的 NativeAOT-LLVM 编译器生成 WASM，最后调用 Binaryen 的 `wasm-opt` 优化。下面从游戏根目录执行，将工作负载自带的优化器加入当前 PowerShell 的 PATH。

```powershell
dotnet workload install wasm-tools-net10
dotnet restore Game.Web/Game.Web.csproj -p:Configuration=Release
$wasmTools = dotnet msbuild Game.Web/Game.Web.csproj -p:Configuration=Release -getProperty:EmscriptenUpstreamBinPath
$env:PATH = $wasmTools.Trim() + [IO.Path]::PathSeparator + $env:PATH
dotnet publish Game.Web/Game.Web.csproj -c Release
```

**部署整个 `Game.Web/bin/Release/site/`。** 也可以传入 `-p:WindEngineWebSiteDirectory=<站点绝对路径>` 指定专用输出目录。目录中的三部分如下。

| 路径 | 内容 |
| --- | --- |
| `index.html` | 默认启动页，或者游戏项目根目录的同名页面 |
| `runtime/` | Bootsharp 绑定、WASM 和启动所需的三个 .NET 模块 `dotnet.js`、`dotnet.native.js`、`dotnet.runtime.js` |
| `wind/` | 浏览器宿主、音频工作线程、`wind-assets/catalogs.list` 和游戏资源 |

构建时还会看到 `bin/Release/net10.0/browser-wasm/publish/`。Bootsharp 从这里组装运行模块。类型声明和诊断脚本留在构建目录，浏览器实际加载的 .NET 启动脚本保存在站点的 `runtime/dotnet/`。

用静态 HTTP 服务预览，正式部署使用 HTTPS。服务器为 `.wasm` 返回 `application/wasm`，为 `.mjs` 和 `.js` 返回 JavaScript MIME。默认 [Auto](../wiki/图形后端选择.md#web) 先试 WebGPU，再试 WebGL 2 和 WebGL 1。用 `?backend=webgl` 或 `?backend=webgpu` 可严格指定 API。保留相对路径即可部署到子目录。

引擎仓库自带的示例可以从仓库根目录运行。预览脚本服务于生成的站点，地址为 `http://127.0.0.1:8765/`。

```powershell
dotnet publish samples/Hello/platforms/Hello.Web -c Release
node tools/serve-web-sample.mjs
```

### 自定义页面和游戏绑定

游戏可在入口项目提供自己的 `index.html`，用 `<WindEngineWebFile Include="style.css;app.mjs" />` 声明其他静态文件。页面提供 canvas，在模块中调用以下入口即可启动。需要额外的 JS 互操作时，传入同步的 `configure({ bindings, host, memory })` 回调，在这里绑定游戏的方法。此时资源系统和内存视图均已就绪，游戏实例即将创建。回调可返回清理函数，宿主关闭时会调用它。

```js
import { startBrowserGame } from './wind/wind-start.mjs';
await startBrowserGame({ canvas: document.querySelector('canvas') });
```

[示例入口](../../samples/Hello/platforms/Hello.Web/Program.cs) · [默认页面](../../src/platforms/WindEngine.Platforms.Web/host/index.html) · [发布规则](../../src/platforms/WindEngine.Platforms.Web/host/WebHost.targets)
