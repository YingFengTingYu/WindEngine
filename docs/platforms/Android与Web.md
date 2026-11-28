# Android 与 Web

[平台目录与共享游戏项目](../平台包与发布.md) · [资源构建](../资源构建.md)

## Android

**准备和创建。** 安装与 .NET SDK 匹配的 Android 工作负载、JDK、Android SDK 和 platform-tools。用 `dotnet workload install android` 安装 .NET 工作负载，用 `adb devices` 确认模拟器或开启 USB 调试的设备可用。

创建 `Game.Android/Game.Android.csproj`，用 `net10.0-android`、`OutputType=Exe`，引用 `WindEngine.Platforms.Android` 和共享游戏项目。设置 `ApplicationId`、`ApplicationTitle`、`ApplicationVersion`、`ApplicationDisplayVersion` 及 `SupportedOSPlatformVersion`。仓库示例的最低 API 是 24。权限和其他 Android 清单项由游戏项目声明。

在 `MainActivity.cs` 中从 `EngineActivity` 派生，在 `CreateApp` 中返回游戏实例。正式窗口的主题、横竖屏和配置变更处理可以参照仓库示例。

```csharp
using Android.App;
using Game.Core;
using WindEngine;
using WindEngine.Platforms.Android;

[Activity(Label = "Game", MainLauncher = true, Exported = true)]
public sealed class MainActivity : EngineActivity
{
    protected override App CreateApp(AppHostServices services) => new GameApp(services);
}
```

参考 [活动入口](../../samples/Hello.Android/MainActivity.cs)、[项目属性](../../samples/Hello.Android/Hello.Android.csproj)与 [.NET Android 工具链安装说明](https://learn.microsoft.com/dotnet/android/getting-started/installation/net-android)。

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

**准备和创建。** 在 .NET 10 SDK 上执行 `dotnet workload install wasm-tools`。用 .NET 11 SDK 构建当前的 `net10.0` 项目时，安装 `wasm-tools-net10`。创建 `Game.Web`，用 `net10.0`、`RuntimeIdentifier=browser-wasm`，引用 `WindEngine.Platforms.Web` 和共享游戏项目。使用仓库示例的互操作方式时，保留项目里的 Bootsharp 引用、`BootsharpName`、`EmccFlags` 等配置。接入要改两边：

- C# 入口从 JS 获取 `IBrowserBridge`，导出创建 `IBrowserSession` 的方法。在这里构造 `BrowserHost` 并传入 `new GameApp(services)`。
- 页面保留 canvas 和模块启动代码，加载 `bin/<BootsharpName>/index.mjs` 与 `wwwroot/wind/wind-browser.mjs`。修改 `BootsharpName` 后同步修改页面 import。创建会话后，由浏览器桥发送帧和输入。

参考 [Web 项目](../../samples/Hello.Web/Hello.Web.csproj)、[托管入口](../../samples/Hello.Web/Program.cs)及[页面 HTML](../../samples/Hello.Web/index.html)。

**发布与预览。** 第一次可以先在引擎仓库运行现成 Web 示例。这两个命令从引擎仓库根目录执行。

```sh
dotnet publish samples/Hello.Web -c Release
node tools/serve-web-sample.mjs
```

打开 `http://127.0.0.1:8765/?backend=webgl`。再用 `?backend=webgpu` 测试 WebGPU 路径。预览脚本只提供仓库样例页面。自己的项目在游戏根目录运行 `dotnet publish Game.Web/Game.Web.csproj -c Release`，检查项目下的 `bin/<BootsharpName>/index.mjs` 和 `wwwroot/wind/wind-assets/catalogs.list` 是否生成。

**部署。** 按页面里的相对路径放置下列文件。`game-web` 对应项目里的 `BootsharpName`。

```text
站点根目录/
├── index.html
├── bin/game-web/          # 保留构建生成的 JS、WASM 及伴随文件
└── wwwroot/wind/          # 浏览器桥、catalogs.list、目录与 bundle
```

把页面引用的 CSS、图片和其他静态资源一并部署。用 HTTP 服务打开，生产站点使用 HTTPS。服务器为 `.wasm` 设置 `application/wasm`，为 `.mjs` 提供 JavaScript MIME 类型。使用 WebGPU 时浏览器需要安全上下文和设备支持。部署到子路径时保留上述相对目录，检查开发者工具的 Network，确认 `index.mjs`、WASM 和 `wind-assets/catalogs.list` 未返回 404 或回退到 HTML。更新游戏时将页面、桥接模块和资源目录作为同一次发布上传。

参考 [Web 资源复制规则](../../src/platforms/WindEngine.Platforms.Web/buildTransitive/WindEngine.Platforms.Web.targets)及 [WebGPU 安全上下文](https://www.w3.org/TR/webgpu/#navigatorgpu)。
