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

### 最低版本

仓库的旧入口声明 iOS 7.0，目标架构为 ARMv7 或 ARM64。使用配套的旧版 SDK、定制运行时和 GLES 2.0。部署时核对 IPA 中的 `MinimumOSVersion` 与架构。

### 创建与发布

**创建。** 新建 `Game.iOS.Legacy`，用 `net10.0`、`OutputType=Exe`，引用 `WindEngine.Platforms.iOS.Legacy`。入口创建 `LegacyIOSHost` 并返回 `host.Run()`。项目设置 `WindLegacyInfoPlist` 指向自己的清单，另用 `WindLegacyBundleAssets` 指定图标和启动资源目录。参考 [旧 iOS 项目](../../samples/Hello/platforms/Hello.iOS.Legacy/Hello.iOS.Legacy.csproj)、[入口](../../samples/Hello/platforms/Hello.iOS.Legacy/Program.cs)及 [Info.plist](../../samples/Hello/platforms/Hello.iOS.Legacy/Info.plist)。

**HTTPS。** 资源下载默认使用宿主的 HTTPS 客户端。调用 `Storage.OpenContentAsync` 时可省略 `client` 参数。应用自己的 API 请求可以通过 `LegacyIOSHttp.CreateClient()` 创建独立客户端。该客户端走旧 iOS 的 NSURLSession，要求 TLS 1.2 及以上，使用系统信任库和随 IPA 打包的补充根证书。请求体和解码后的响应体分别有 16 MiB 上限，资源分包应留出余量。账号请求可关闭自动跳转。

**打 IPA。** 准备 Mac、Python 3、iPhoneOS9.3 SDK 和配套的旧 iOS NativeAOT 运行时。运行时版本和所需的发布载荷见 [工具链记录](../../provenance/platform-toolchains.json)。默认封装 ARMv7 与 ARM64，最低 iOS 7。可用 `WindLegacyArchitectures=arm` 或 `arm64` 发布单架构。

```sh
dotnet msbuild Game.iOS.Legacy/Game.iOS.Legacy.csproj -restore -t:WindLegacyIOSPackage \
  -p:Configuration=Release -p:WindLegacyRuntimeRoot=/path/to/runtime \
  -p:WindLegacySdk=/path/to/iPhoneOS9.3.sdk -p:WindLegacyOutput="$PWD/dist/ios-legacy" \
  -p:WindLegacySigningIdentity="YOUR_SIGNING_IDENTITY" \
  -p:WindLegacyProvisioningProfile=/path/to/game.mobileprovision
```

**安装。** 流程输出 IPA，文件名取自应用 bundle 的可执行文件名。开发安装用设备认可的签名和描述文件，实际需要时用 `WindLegacyEntitlements` 传入 entitlement 文件。默认 `-` 签名只供构建校验。用支持目标旧系统的设备管理工具安装有有效设备签名的 IPA，在目标架构上检查启动、触摸和资源加载。参考 [旧 iOS 打包目标](../../src/platforms/WindEngine.Platforms.iOS.Legacy/buildTransitive/WindEngine.Platforms.iOS.Legacy.targets)。

## Metal 像素回归

在 WindEngine 根目录运行。测试用真实 Metal 设备绘制离屏纹理并回读像素，覆盖混合、多个颜色附件、辅助纹理切换与清空、实例化网格、深度和光照。程序完成后退出。两端使用同一组断言。安装与 Xcode 匹配的 .NET 10 苹果工作负载。在同时装有多个 SDK 的 Mac 上，先用 `dotnet --version` 与 `dotnet workload list` 核对所选 SDK。

```sh
project=tests/RenderEffectBlend
dotnet build "$project" -p:WindEngineAppleTarget=net10.0-macos -r osx-arm64
"$project/bin/Debug/net10.0-macos/osx-arm64/RenderEffectBlend.app/Contents/MacOS/RenderEffectBlend"
```

iOS 在一台已启动的 iPhone 模拟器上运行。以下命令不启动新设备。部署后检查控制台末尾的 Metal 像素测试结果，`simctl launch` 的成功退出仅表示应用已启动。

```sh
project=tests/RenderEffectBlend
dotnet build "$project" -p:WindEngineAppleTarget=net10.0-ios -r iossimulator-arm64
xcrun simctl install booted "$project/bin/Debug/net10.0-ios/iossimulator-arm64/RenderEffectBlend.app"
xcrun simctl launch --console booted org.windengine.tests.rendereffectblend 2>&1 | grep -E 'metal API [0-9]+, [0-9]+ color targets: PASS'
```

复测 [Metal 低版本路径](../wiki/图形后端.md#windenginegraphicsmetal) 时，macOS 可在上面的可执行文件后加 `Metal --legacy`。iOS 模拟器安装完成后可运行以下命令。检查 MSL 1.0、1.1、1.2 的网格和单采样读回结果，以及 MSL 2.0 的特效与计算读回结果。

```sh
SIMCTL_CHILD_MTL_DEBUG_LAYER=1 xcrun simctl launch --console booted org.windengine.tests.rendereffectblend -app-arg=Metal -app-arg=--legacy
```
