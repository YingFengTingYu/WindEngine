# Apple 平台

[平台目录与共享游戏项目](../平台包与发布.md)

现代 Apple 目标在 Mac 上构建。安装与 SDK 工作负载匹配的 Xcode，完成首次设置，并确认 `xcodebuild -version` 指向要使用的版本。在 Mac 上安装本次要构建的平台工作负载，例如 `dotnet workload install ios tvos maccatalyst macos`。模拟器运行时通过 Xcode 下载。以下命令在游戏根目录执行。签名示例中的名称与标识都换成自己的。

iOS、tvOS 和 Mac Catalyst 使用 UIKit。保留对应样例的 `UIApplication.Main`、带 `[Register]` 的 delegate 和场景清单。将入口的 `using WindEngine.Samples` 改成 `using Game.Core`，并将 delegate 的 `CreateApp` 改为创建 `Game.Core.GameApp`。每个入口项目设置自己的 `ApplicationId`、显示名称和版本，按平台添加图标、启动界面及权限说明，检查签名描述文件里的应用标识一致。参考 [Xcode 模拟器与真机运行说明](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)及 [Apple 目标的 .NET 构建属性](https://learn.microsoft.com/dotnet/ios/building-apps/build-properties)。

## iOS

### 最低版本

入口项目的部署下限是 iOS／iPadOS 15.0，由 `SupportedOSPlatformVersion` 指定。App Store 需要的 Xcode 和 SDK 版本另外检查。

### 创建与发布

**创建。** 新建 `Game.iOS`，用 `net10.0-ios`、`OutputType=Exe`，引用 `WindEngine.Platforms.iOS`。复制 [iOS 入口](../../samples/Hello/platforms/Hello.iOS/Program.cs)和 [Info.plist](../../samples/Hello/platforms/Hello.iOS/Info.plist) 的结构，应用 delegate 派生自 `IOSAppDelegate`。根据设备设置最低系统版本和屏幕方向。

iOS 宿主默认支持横屏。竖屏游戏可在 delegate 的 `HostOptions` 中设置 `SupportedOrientations = UIInterfaceOrientationMask.Portrait`，同时在 `Info.plist` 的 `UISupportedInterfaceOrientations` 中声明 `UIInterfaceOrientationPortrait`。

**模拟器。** 在 Apple Silicon Mac 上先启动一个 iOS 模拟器，再执行下列命令。Intel Mac 使用 `iossimulator-x64`。最后一条命令的参数是项目实际设置的 `ApplicationId`。

```sh
dotnet build Game.iOS/Game.iOS.csproj -c Debug -r iossimulator-arm64
xcrun simctl list devices booted
xcrun simctl install booted Game.iOS/bin/Debug/net10.0-ios/iossimulator-arm64/Game.iOS.app
xcrun simctl launch booted com.example.game
```

**真机发布。** 在 Mac 上准备与应用标识匹配的签名证书及描述文件。开发安装使用包含目标设备的描述文件，按设备要求开启开发者模式。发布到真机的 RID 使用 `ios-arm64`。

```sh
dotnet publish Game.iOS/Game.iOS.csproj -c Release -r ios-arm64 \
  -p:BuildIpa=true -p:CodesignKey="Apple Development: YOUR NAME (TEAMID)" \
  -p:CodesignProvision="YOUR_IOS_PROFILE"
find Game.iOS/bin/Release -name '*.ipa'
```

把已签名 IPA 通过 Xcode 的设备管理界面安装到已配对的测试设备。通过 TestFlight 或 App Store 发布时换用相应的分发签名与归档配置。参考 [Apple 设备安装说明](https://developer.apple.com/documentation/xcode/managing-apps-on-devices)及 [开发者模式](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device)。

## tvOS

### 最低版本

入口项目的部署下限是 tvOS 15.0，由 `SupportedOSPlatformVersion` 指定。发布前在打算支持的最低系统上试一遍遥控器导航和返回操作。

### 创建与发布

**创建。** 新建 `Game.tvOS`，用 `net10.0-tvos`、`OutputType=Exe`，引用 `WindEngine.Platforms.tvOS`。应用 delegate 派生自 `TVOSAppDelegate`。沿用样例的 tvOS 设备族设置和启动场景，加入游戏自己的 tvOS 图标资源。在初版中给菜单设置默认焦点，确保遥控器能进入并退出页面。参考 [tvOS 入口](../../samples/Hello/platforms/Hello.tvOS/Program.cs)和 [Info.plist](../../samples/Hello/platforms/Hello.tvOS/Info.plist)。

**模拟器和真机。** Apple Silicon 模拟器使用 `tvossimulator-arm64`，Intel 变体为 `tvossimulator-x64`。真机用 `tvos-arm64`。先在 Xcode 与测试 Apple TV 配对，然后用匹配 tvOS 应用标识和设备的签名配置发布。

```sh
dotnet build Game.tvOS/Game.tvOS.csproj -c Debug -r tvossimulator-arm64
xcrun simctl install booted Game.tvOS/bin/Debug/net10.0-tvos/tvossimulator-arm64/Game.tvOS.app
xcrun simctl launch booted com.example.game.tv

dotnet publish Game.tvOS/Game.tvOS.csproj -c Release -r tvos-arm64 \
  -p:BuildIpa=true -p:CodesignKey="Apple Development: YOUR NAME (TEAMID)" \
  -p:CodesignProvision="YOUR_TVOS_PROFILE"
find Game.tvOS/bin/Release -name '*.ipa'
```

选择已启动的 tvOS 模拟器执行 `simctl` 命令。真机安装在 Xcode 的设备界面中选择配对的 Apple TV 与生成的归档。商店渠道按分发证书和对应应用记录上传。参考 [Apple TV 配对与真机测试](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)。

## Mac Catalyst

### 最低版本

项目声明的 Mac Catalyst API 下限是 15.0，对应 macOS 12 Monterey。发布时还要遵守所选 .NET／Xcode 工具链和所有原生依赖的部署要求。

### 创建与发布

**创建。** 新建 `Game.MacCatalyst`，用 `net10.0-maccatalyst`、`OutputType=Exe`，引用 `WindEngine.Platforms.MacCatalyst`。使用 UIKit 的 `UIApplication.Main` 和 `MacCatalystAppDelegate`，保留样例里为 UIKit 准备的场景清单。默认后端为 Metal。参考 [Mac Catalyst 入口](../../samples/Hello/platforms/Hello.MacCatalyst/Program.cs)与 [Info.plist](../../samples/Hello/platforms/Hello.MacCatalyst/Info.plist)。

**运行和发布。** Apple Silicon 用 `maccatalyst-arm64`，Intel Mac 用 `maccatalyst-x64`。发布后从命令输出或以下查询中取实际 APP 路径。

```sh
dotnet publish Game.MacCatalyst/Game.MacCatalyst.csproj -c Release -r maccatalyst-arm64
find Game.MacCatalyst/bin/Release -type d -name 'Game.MacCatalyst.app'
open /path/to/Game.MacCatalyst.app
```

**部署。** 本机打开整个 APP 检查窗口、输入和资源。站外分发前，按所选渠道签名和公证，交付完整 APP 或签名安装包。需要 SDK 产出安装包时设置 `CreatePackage=true`，同时配置该渠道使用的应用与安装包签名。参考 [.NET Apple 构建产物](https://learn.microsoft.com/dotnet/ios/building-apps/build-targets)及 [Apple 公证说明](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)。

## macOS

### 最低版本

AppKit 入口的部署下限声明为 macOS 12.0。具体发布版本还要满足所用 .NET 运行时、SDK 和原生库的约束。[.NET 在 macOS 上的支持范围](https://learn.microsoft.com/dotnet/core/install/macos)

### 创建与发布

**创建。** 新建 `Game.macOS`，用 `net10.0-macos`、`OutputType=Exe`，引用 `WindEngine.Platforms.macOS`。采用 AppKit 入口。在 `Program.cs` 先调用 `NSApplication.Init()`，设置 `NSApplication.SharedApplication.Delegate` 为派生自 `MacOSAppDelegate` 的对象，再调用 `NSApplication.Main(args)`。参考 [macOS 入口](../../samples/Hello/platforms/Hello.macOS/Program.cs)和 [Info.plist](../../samples/Hello/platforms/Hello.macOS/Info.plist)。

**运行和发布。** Apple Silicon 用 `osx-arm64`，Intel Mac 用 `osx-x64`。发布后打开 APP，分别在需要支持的架构上测试。

```sh
dotnet publish Game.macOS/Game.macOS.csproj -c Release -r osx-arm64
find Game.macOS/bin/Release -type d -name 'Game.macOS.app'
open /path/to/Game.macOS.app
```

**部署。** 交付完整 APP，内含启动文件、运行库和资源。要做站外发行，按 Apple 流程使用 Developer ID 签名、公证并装订公证票据，随后使用目标机检查启动。走 Mac App Store 时使用相应分发身份与应用配置。参考 [Apple 公证说明](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)。

## 旧 iOS

### 目标和工具链

平台包和应用入口使用 `net11.0-ioslegacy`。游戏共享类库可以继续使用 `net10.0`。在 Apple 芯片 Mac 上激活 NativeAOT_Apple 的独立 .NET 11 CLI，用 `dotnet workload list` 确认存在 `ioslegacy`。下列发布目录约定使用工作负载 9.3.7。真机回归使用工作负载 9.3.4、现代 Clang 和 iPhoneOS 9.3 真机 SDK，详见[工具链记录](../../provenance/platform-toolchains.json)。部署下限为 iOS 7.0，真机回归使用 iOS 10.0.2。旧版模拟器不受支持。

### 创建入口

新建 C# 可执行项目，设置 `TargetFramework` 为 `net11.0-ioslegacy` 和独立的 `ApplicationId`。通过[本地包源](../平台包与发布.md#准备包源)引用同版本的 `WindEngine.Platforms.iOS.Legacy` 和 `WindEngine.Build`。在项目根目录放置 [Info.plist](../../samples/Hello/platforms/Hello.iOS.Legacy/Info.plist)，自定义路径可设置 `WindLegacyInfoPlist`。需要额外资源时使用 `BundleResource`。

参考 [Hello 入口](../../samples/Hello/platforms/Hello.iOS.Legacy/Program.cs)，在 `Main` 中创建 `LegacyIOSHost`，传入游戏工厂并返回 `host.Run()`。宿主通过 C# 绑定接入 UIKit 和 GLKView。工作负载负责 NativeAOT 编译，不需要设置 `PublishAot`、`PublishTrimmed` 或 `SelfContained`。

### 构建和发布

在激活工作负载的终端，从 WindEngine 根目录执行以下命令。两个示例默认关闭签名。普通构建选择 ARM64 真机，发布选择 ARMv7 和 ARM64 双架构。创建自己的入口时，普通构建请指定真机 RID 或像[示例项目](../../samples/Hello/platforms/Hello.iOS.Legacy/Hello.iOS.Legacy.csproj)一样设置默认值。

```sh
app=samples/Hello/platforms/Hello.iOS.Legacy
dotnet build "$app"
dotnet publish "$app" -c Release
dotnet publish "$app" -c Release -r ioslegacy-arm
dotnet publish "$app" -c Release -r ioslegacy-universal
dotnet publish samples/UiGallery/platforms/UiGallery.iOS.Legacy -c Release -r ioslegacy-arm64
```

`ioslegacy-arm`、`ioslegacy-arm64` 和 `ioslegacy-universal` 分别生成 ARMv7、ARM64 和双架构程序。普通 `dotnet build` 默认生成 APP。直接运行 `dotnet publish` 时，APP 和 dSYM 位于项目的 `bin/Release/net11.0-ioslegacy/ioslegacy-universal/` 下。其 `publish/` 子目录包含 IPA 和 dSYM 副本。用 `-o` 更改发布目录时，APP 仍在构建目录。`BuildIpa=false` 关闭 IPA 打包，`CopyDSYMToPublishDirectory=false` 关闭符号复制，`ArchiveOnBuild=true` 独立生成 Xcode 归档。

`EnableCodeSigning=false` 仍可生成含 `Payload/<名称>.app` 的未签名 IPA，安装前需自行签名。启用签名时设置 `EnableCodeSigning=true`、`CodesignKey` 和指向描述文件的 `CodesignProvision`。按需传入 `CodesignEntitlements`。

**HTTPS。** 资源下载默认使用宿主的 HTTPS 客户端。调用 `Storage.OpenContentAsync` 时可省略 `client` 参数。应用自己的 API 请求可以通过 `LegacyIOSHttp.CreateClient()` 创建独立客户端。该客户端走旧 iOS 的 NSURLSession，要求 TLS 1.2 及以上，使用系统信任库和随 IPA 打包的补充根证书。请求体和解码后的响应体分别有 16 MiB 上限，资源分包应留出余量。账号请求可关闭自动跳转。

## Metal 像素回归

在仓库根目录用 .NET 10 SDK 运行。以下命令在 Apple 芯片 Mac 上将纯 `net10.0` 测试程序发布成 NativeAOT 可执行文件，使用本机 GPU 离屏绘制并回读像素。先编译 Metal 专用 WindFX 资源，再分别检查系统默认路径、低版本、计算及多重采样。

```sh
out="$PWD/artifacts/metal-probe"
dotnet run --project tests/WindEngine.Tests -- --metal-shaders "$out/effects"
dotnet publish tests/RenderEffectBlend -c Release -r osx-arm64 \
  -p:WindEngineTestTarget=metal -p:WindEngineTestAot=true -o "$out/app"
"$out/app/RenderEffectBlend" --effects="$out/effects"
"$out/app/RenderEffectBlend" --effects="$out/effects" --legacy
"$out/app/RenderEffectBlend" --effects="$out/effects" --metal-commands=classic
"$out/app/RenderEffectBlend" --effects="$out/effects" --compute
"$out/app/RenderEffectBlend" --msaa
```

测试程序默认自动选择命令队列。支持 Metal 4 的设备可以再运行一次 `--metal-commands=4`，与 `--metal-commands=classic` 比较。`--legacy` 为每个驱动单独设置 MSL 上限，检查 1.1、1.2、2.0，iOS 还检查 1.0。前后各创建一次不限版本的驱动，确认版本、命令队列和计时选项没有受其他实例影响。更多选项见 [Metal 驱动](../wiki/图形后端.md#windenginegraphicsmetal)。

**iOS 模拟器。** 安装和 Xcode 匹配的 .NET 10 iOS 工作负载，启动一台 arm64 iPhone 模拟器。在仓库根目录运行以下脚本。可将模拟器 UDID 作为第一个参数传入。脚本在临时目录构建 NativeAOT，组装和签名模拟器应用，检查低版本、传统队列和自动协商的像素断言。

```sh
tests/RenderEffectBlend/run-metal-ios.sh
```
