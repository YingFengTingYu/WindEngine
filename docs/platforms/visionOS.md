# visionOS

使用 `WindEngine.Platforms.visionOS` 在 Apple Vision Pro 上运行可调整大小的 UIKit 窗口。入口是普通的 `net11.0` 可执行项目，可引用现有 `net10.0` 游戏库。发布时由定制的 .NET 11 NativeAOT 编译器、Xcode 和 MSBuild 的 `WindVisionOSPackage` 目标生成原生 ARM64 应用。

visionOS 使用的输入、音频、无障碍、系统交互和原生语音源码均随该平台目录维护，不直接编译其他平台目录。例行同步时应显式复制和验证；Metal 驱动与着色器仍共用图形层的实现。

## 准备工具链

在 Apple 芯片 Mac 上安装 .NET 11 SDK、完整 Xcode 和 visionOS SDK、CMake、Ninja、Python 3.9 或更新版本。运行示例还需要 Apple Vision Pro 模拟器运行时。首次构建需要从 NuGet.org 还原工具和依赖。实测环境为 SDK 11.0.100、Xcode 27.2、visionOS 27.2 模拟器、CMake 3.31。

下面的命令从 WindEngine 仓库根目录运行。已有 NativeAOT_libnx 仓库时，请使用独立的 visionOS 检出目录，保留 Switch 或旧 iOS 工作目录。版本记录在 [platform-toolchains.json](../../provenance/platform-toolchains.json)。

```sh
git clone --single-branch --branch codex/visionos --depth 1 \
  https://github.com/YingFengTingYu/NativeAOT_libnx_old.git ../NativeAOT_libnx
python3 ../NativeAOT_libnx/ports/apple/build.py
xcrun simctl list devices available
export VISION_SIM='<Apple Vision Pro 模拟器 UDID>'
xcrun simctl bootstatus "$VISION_SIM" -b
python3 ../NativeAOT_libnx/ports/visionos/smoke.py --device "$VISION_SIM"
```

[运行时移植说明](https://github.com/YingFengTingYu/NativeAOT_libnx_old/blob/4782643f670134e334814f7e8db61fb4657c6432/ports/visionos/README.md) 介绍了两个目标和独立测试。运行时从源代码构建 ILCompiler、CoreLib、GC 和原生系统库，并复用 .NET 11 iOS ARM64 框架包中的其余托管 IL。它使用自己的发布流程，不需要向系统 .NET SDK 注册工作负载或 RID。请保留 `net11.0` 框架名，通过 `WindVisionTarget` 选平台。

## 启动示例

```sh
project=samples/Hello/platforms/Hello.visionOS
dotnet msbuild "$project/Hello.visionOS.csproj" -restore \
  -t:WindVisionOSPackage -p:Configuration=Release
xcrun simctl install "$VISION_SIM" "$project/bin/Release/net11.0/visionossimulator-arm64/Hello.visionOS.app"
xcrun simctl launch --terminate-running-process --console "$VISION_SIM" org.windengine.hello.visionos
```

| 示例 | 项目 | 应用标识 |
| --- | --- | --- |
| 多语言文字和 Emoji | [Hello](../../samples/Hello/platforms/Hello.visionOS) | `org.windengine.hello.visionos` |
| UI、资源与教程 | [UiGallery](../../samples/UiGallery/platforms/UiGallery.visionOS) | `org.windengine.uigallery.visionos` |
| GPU 动态等高线 | [ComputeShader](../../samples/ComputeShader/platforms/ComputeShader.visionOS) | `org.windengine.computeshader.visionos` |

其余示例使用同样的目录结构。将命令中的 `Hello` 全部换成示例名，启动时使用对应的应用标识。工具链放在其他目录时，给 MSBuild 传入 `-p:WindVisionRuntimeRoot=/absolute/path/to/NativeAOT_libnx`。

## 接入游戏

参照 [Hello 入口](../../samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj)，设置 `OutputType=Exe`、`ApplicationId`、`ApplicationTitle` 和 `WindVisionRuntimeRoot`。引用共享游戏项目。使用本地 NuGet 源时，先分别打包当前分支的 `src/WindEngine` 和 `src/platforms/WindEngine.Platforms.visionOS`，在入口项目引用同版本的 `WindEngine.Platforms.visionOS`。NuGet 会自动导入发布目标，此时应去掉示例中手写的 `Import`。只运行 `dotnet build` 会得到托管程序集。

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

附加 Info.plist 字段可通过 `WindVisionInfoPlist` 提供。宿主负责写入标识、版本和场景配置。使用麦克风前需要提供 `NSMicrophoneUsageDescription`，应用主动启动录音时才会请求权限。通知权限也须由应用明确请求。

## 真机构建

```sh
dotnet msbuild samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj \
  -restore -t:WindVisionOSPackage -p:Configuration=Release -p:WindVisionTarget=visionos-arm64
```

输出位于项目的 `bin/Release/net11.0/visionos-arm64/`。默认临时签名仅用于检查生成物。安装到已注册的设备时，使用与团队和描述文件匹配的应用标识，并同时设置 `WindVisionSigningIdentity`、`WindVisionProvisioningProfile` 和 `WindVisionEntitlements`。签名和描述文件由开发者提供，构建脚本会校验签名。设置 `WindEngineAppPlatform=visionos` 并配置图标源后，发布脚本会在签名前调用 Xcode actool 编译分层图标。应用商店分发和归档流程尚未覆盖。

## 验证范围

在已启动的模拟器上运行以下命令。工具链目录可通过 `--runtime` 指定。

```sh
python3 tests/RenderEffectBlend/verify-visionos.py "$VISION_SIM"
```

脚本构建测试应用，逐项检查混合、实例化网格与光照、计算结果、文字、MSAA 回退、ETC2 和 ASTC 像素、存档、语音枚举及清空测试应用的待发通知。已验证的模拟器将 4× MSAA 请求回退到 1×。真机的采样数和 BC 格式支持由设备能力决定。

当前只实测了模拟器窗口。真机安装、手柄、捏合操作、系统文件选择器、实际录音、通知送达与 VoiceOver 操作仍需交互验证。暂未接入沉浸式双眼渲染、ARKit 手部追踪、原始视线数据、重力传感器、手柄振动、物理键盘轮询、独占全屏或自定义系统指针。
