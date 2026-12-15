# visionOS

使用 `WindEngine.Platforms.visionOS` 在 Apple Vision Pro 上运行可调整大小的 UIKit 窗口。入口项目在激活本地 visionOS SDK 后使用 `net11.0-visionos`，通过 `dotnet publish` 生成 ARM64 应用。可复用现有 `net10.0` 游戏库。本文命令从 WindEngine 仓库根目录运行。

visionOS 使用的输入、音频、无障碍、系统交互和原生语音源码均随该平台目录维护，不直接编译其他平台目录。例行同步时应显式复制和验证。Metal 驱动与着色器仍共用图形层的实现。

## 使用本地 visionOS SDK

已使用 NativeAOT_Apple 本地源安装工作负载时，在新的 bash 或 zsh 中运行以下命令。新终端需重新激活。SDK 根据 `-r` 选择 Xcode 的 XRSimulator 或 XROS。未指定时默认使用模拟器。

```sh
source "$HOME/.local/share/NativeAOT_Apple/visionos-cli/activate.sh"
dotnet workload list
project=samples/Hello/platforms/Hello.visionOS
dotnet publish "$project" -c Release -r visionossimulator-arm64 -o artifacts/visionos/visionossimulator-arm64
dotnet publish "$project" -c Release -r visionos-arm64 -o artifacts/visionos/visionos-arm64
xcrun simctl list devices available
export VISION_SIM='<Apple Vision Pro 模拟器 UDID>'
xcrun simctl bootstatus "$VISION_SIM" -b
dotnet run --project "$project" -c Release
```

`dotnet run` 会自动打包、安装、启动并转发日志，可以单独执行。只有一个 visionOS 模拟器已启动时可跳过 `VISION_SIM` 配置。真机使用上面的发布命令。

[入口配置](../../build/VisionOS.props) 从工作负载读取目标框架。[平台包](../../src/platforms/WindEngine.Platforms.visionOS/buildTransitive/WindEngine.Platforms.visionOS.targets) 负责注册原生源文件、系统框架、许可文件和 `WindScene`。可以用 `-p:WindVisionUseSdk=true` 明确要求 SDK 模式。只用 `dotnet build` 可编译托管程序集。

### 安装 SDK

本地开发分支提供独立 CLI 和开发模式，两种方式任选一种。独立 CLI 使用 `dotnet workload install` 注册 SDK 和项目模板。首次安装时在解压后的本地源目录执行以下命令，完成后回到 WindEngine 根目录。

```sh
python3 bootstrap.py
source "$HOME/.local/share/NativeAOT_Apple/visionos-cli/activate.sh"
dotnet workload install visionos --source "$VISIONOS_WORKLOAD_FEED" --skip-manifest-update
```

如果已有 NativeAOT_Apple 的 SDK 源码，可从 WindEngine 根目录用 `python3 ../NativeAOT_Apple/ports/visionos/sdk/feed.py --archive` 生成安装包。也可在新终端用下面的开发模式直接加载 SDK，保留系统 .NET 的其他工作负载。

```sh
sdk="$HOME/.local/share/NativeAOT_Apple/visionos-sdk"
python3 ../NativeAOT_Apple/ports/visionos/sdk/install.py --output "$sdk"
source "$sdk/activate.sh"
```

## 使用独立运行时

[platform-toolchains.json](../../provenance/platform-toolchains.json) 固定了可独立使用的公开运行时提交。该提交只提供底层移植。还没有本地 SDK 时可以沿用 `WindVisionOSPackage`。已有源码目录可跳过克隆。

在 Apple 芯片 Mac 上安装 .NET 11 SDK、完整 Xcode 和 visionOS SDK、CMake、Ninja、Python 3.9 或更新版本。运行示例还需要 Apple Vision Pro 模拟器运行时。首次构建需要从 NuGet.org 还原工具和依赖。实测环境为 SDK 11.0.100、Xcode 27.2、visionOS 27.2 模拟器、CMake 3.31。

```sh
git clone --single-branch --branch codex/visionos --depth 1 \
  https://github.com/YingFengTingYu/NativeAOT_Apple.git ../NativeAOT_Apple
python3 ../NativeAOT_Apple/ports/apple/build.py
xcrun simctl list devices available
export VISION_SIM='<Apple Vision Pro 模拟器 UDID>'
xcrun simctl bootstatus "$VISION_SIM" -b
python3 ../NativeAOT_Apple/ports/visionos/smoke.py --device "$VISION_SIM"
```

[运行时移植说明](https://github.com/YingFengTingYu/NativeAOT_Apple/blob/9f5001f64fb538a01dd1eb8c647aca321af1273d/ports/visionos/README.md) 介绍了两个目标和独立测试。运行时从源代码构建 ILCompiler、CoreLib、GC 和原生系统库，并复用 .NET 11 iOS ARM64 框架包中的其余托管 IL。独立模式使用基础框架，通过 `WindVisionTarget` 选择平台。

### 独立模式启动示例

```sh
project=samples/Hello/platforms/Hello.visionOS
dotnet msbuild "$project/Hello.visionOS.csproj" -restore \
  -t:WindVisionOSPackage -p:WindVisionUseSdk=false -p:Configuration=Release
xcrun simctl install "$VISION_SIM" "$project/bin/Release/net11.0/visionossimulator-arm64/Hello.visionOS.app"
xcrun simctl launch --terminate-running-process --console "$VISION_SIM" org.windengine.hello.visionos
```

## 示例项目

| 示例 | 项目 | 应用标识 |
| --- | --- | --- |
| 多语言文字和 Emoji | [Hello](../../samples/Hello/platforms/Hello.visionOS) | `org.windengine.hello.visionos` |
| UI、资源与教程 | [UiGallery](../../samples/UiGallery/platforms/UiGallery.visionOS) | `org.windengine.uigallery.visionos` |
| GPU 动态等高线 | [ComputeShader](../../samples/ComputeShader/platforms/ComputeShader.visionOS) | `org.windengine.computeshader.visionos` |

其余示例使用同样的目录结构。将命令中的 `Hello` 全部换成示例名，启动时使用对应的应用标识。独立运行时放在其他目录时，给 MSBuild 传入 `-p:WindVisionRuntimeRoot=/absolute/path/to/NativeAOT_Apple`。

## 接入游戏

参照 [Hello 入口](../../samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj)，设置 `OutputType=Exe`、`ApplicationId` 和 `ApplicationTitle`。独立模式还可指定 `WindVisionRuntimeRoot`。引用共享游戏项目。使用本地 NuGet 源时，先分别打包当前分支的 `src/WindEngine` 和 `src/platforms/WindEngine.Platforms.visionOS`，在入口项目引用同版本的 `WindEngine.Platforms.visionOS`。NuGet 会自动导入发布目标，此时应去掉示例中手写的平台 `.targets` 导入。只运行 `dotnet build` 会得到托管程序集。

```csharp
using Game.Core;
using WindEngine.Platforms.visionOS;

using var host = new VisionOSHost(services => new GameApp(services),
    new VisionOSHostOptions(Width: 960, Height: 540, EnableAudio: true, MaxFramesPerSecond: 60));
return host.Run();
```

`Width` 和 `Height` 是游戏逻辑尺寸。系统决定窗口位置和物理尺寸，宿主跟随 Metal drawable 刷新像素尺寸、安全区和输入坐标。主线程调用 `Run()`。一个进程使用一个窗口场景。遵循 NativeAOT 裁剪约束，避免动态生成代码，JSON 序列化建议使用源生成器。

| 模块 | 已接入的能力 |
| --- | --- |
| 渲染 | [MTKView](https://developer.apple.com/documentation/MetalKit/MTKView)、2D、3D、离屏、多颜色附件、计算着色器、纹理上传与回读。按设备能力选择压缩格式和采样数 |
| 输入 | UIKit 传递的触摸和间接点选、文本编辑、输入法组合、剪贴板、扩展型手柄 |
| 音频与无障碍 | 音频队列、前后台及音频中断、麦克风接口、系统语音合成、VoiceOver 元素与操作 |
| 存储与系统 | 随包资源、存档、缓存、内容目录、首选语言、系统文件导入导出、HTTP(S) 链接、异常弹窗、本地通知 |

SDK 模式默认合并项目目录的 `Info.plist`，可通过 `VisionOSInfoPlist` 更改路径。独立模式使用 `WindVisionInfoPlist`。宿主负责写入标识、版本和场景配置。使用麦克风前需要提供 `NSMicrophoneUsageDescription`，应用主动启动录音时才会请求权限。通知权限也须由应用明确请求。

## 真机构建

SDK 模式使用上面的 `dotnet publish` 真机命令。临时签名可用于检查包结构，安装到已注册的设备需要匹配 `ApplicationId` 的证书、描述文件和权限文件。分别传入 `CodesignKey`、`CodesignProvision` 和 `CodesignEntitlements`。SDK 的版本和最低系统要求来自 NativeAOT_Apple 的 `ports/apple/Versions.props`。

下面是独立运行时的真机命令。

```sh
dotnet msbuild samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj \
  -restore -t:WindVisionOSPackage -p:WindVisionUseSdk=false -p:Configuration=Release -p:WindVisionTarget=visionos-arm64
```

输出位于项目的 `bin/Release/net11.0/visionos-arm64/`。默认临时签名仅用于检查生成物。安装到已注册的设备时，使用与团队和描述文件匹配的应用标识，并同时设置 `WindVisionSigningIdentity`、`WindVisionProvisioningProfile` 和 `WindVisionEntitlements`。签名和描述文件由开发者提供，构建脚本会校验签名。应用商店分发、图标目录和归档流程尚未覆盖。

## 验证范围

在已激活工作负载的终端和已启动的模拟器上运行以下命令。省略 `--sdk` 可单独验证兼容路径，此时工具链目录可通过 `--runtime` 指定。

```sh
python3 tests/RenderEffectBlend/verify-visionos.py "$VISION_SIM" --sdk
```

脚本构建测试应用，逐项检查混合、实例化网格与光照、计算结果、文字、MSAA 回退、ETC2 和 ASTC 像素、存档、语音枚举及清空测试应用的待发通知。已验证的模拟器将 4× MSAA 请求回退到 1×。真机的采样数和 BC 格式支持由设备能力决定。

当前只实测了模拟器窗口。真机安装、手柄、捏合操作、系统文件选择器、实际录音、通知送达与 VoiceOver 操作仍需交互验证。暂未接入沉浸式双眼渲染、ARKit 手部追踪、原始视线数据、重力传感器、手柄振动、物理键盘轮询、独占全屏或自定义系统指针。
