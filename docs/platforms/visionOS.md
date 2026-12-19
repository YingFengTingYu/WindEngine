# visionOS

`WindEngine.Platforms.visionOS` 在 Apple Vision Pro 上创建一个可调整大小的 UIKit 窗口。入口项目使用 `net11.0-visionos`，可以引用 `net10.0` 游戏库。平台宿主通过 `Microsoft.visionOS.dll` 调用系统 API。图形驱动由 `WindEngine.Graphics.Metal` 独立编译。

## 环境

在 Apple 芯片 Mac 上使用 Xcode、visionOS SDK、.NET 11、Python 3.9 及以上版本。模拟器测试还需要 Apple Vision Pro 运行时。SDK 源码和版本见 [platform-toolchains.json](../../provenance/platform-toolchains.json)。此分支依赖本地实验版 macios workload 的 `VisionOSRegistrarAssembly`、Audio Queue 和 Metal 绑定。旧版 SDK 可能无法注册平台程序集中的代理。

解压本地 SDK 归档，在解压目录打开终端。下面的命令创建独立的 CLI，后续终端只需重新加载 `activate.sh`。

```sh
python3 visionos-macios/bootstrap.py --output "$PWD/cli"
source "$PWD/cli/activate.sh"
dotnet workload install visionos --source "$VISIONOS_WORKLOAD_FEED" --skip-manifest-update
dotnet workload list
```

## 模拟器

从 WindEngine 仓库根目录运行。将 `VISION_SIM` 设置为已启动的模拟器 UDID。

```sh
xcrun simctl list devices booted
project=samples/Hello/platforms/Hello.visionOS
dotnet publish "$project/Hello.visionOS.csproj" -c Release -r visionossimulator-arm64 -o "$project/bin/simulator"
xcrun simctl install "$VISION_SIM" "$project/bin/simulator/Hello.visionOS.app"
xcrun simctl launch --terminate-running-process --console "$VISION_SIM" org.windengine.hello.visionos
```

| 示例 | 项目 | 应用标识 |
| --- | --- | --- |
| 多语言文字和 Emoji | [Hello](../../samples/Hello/platforms/Hello.visionOS) | `org.windengine.hello.visionos` |
| UI、资源与教程 | [UiGallery](../../samples/UiGallery/platforms/UiGallery.visionOS) | `org.windengine.uigallery.visionos` |
| GPU 动态等高线 | [ComputeShader](../../samples/ComputeShader/platforms/ComputeShader.visionOS) | `org.windengine.computeshader.visionos` |

## 接入游戏

运行 `dotnet new visionos -n MyGame`，在入口项目引用游戏项目和同版本的 `WindEngine.Platforms.visionOS` 包。NuGet 会自动引入引擎与 Metal 依赖，并导入场景注册和资源处理目标。使用源码引用时，参照 [Hello 入口](../../samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj) 显式引入这些目标。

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
dotnet publish samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj -c Release -r visionos-arm64 -o artifacts/visionos-device
```

默认使用临时签名，产物用于检查架构、资源和签名结构。安装到已注册设备需设置对应的应用标识、`WindVisionSigningIdentity`、`WindVisionProvisioningProfile` 和 `WindVisionEntitlements`。配置 `WindEngineAppPlatform=visionos` 和图标后，资源脚本通过 Xcode actool 编译分层图标。工作负载负责链接、打包和签名。

## 验证

```sh
python3 tests/RenderEffectBlend/verify-visionos.py "$VISION_SIM" --sdk
```

测试会检查编译器引用的 SDK、发布清单中的注册器和回调、场景配置以及签名，再在模拟器运行渲染、计算、文字、MSAA、纹理、系统服务和文本编辑用例。程序化编辑测试覆盖 UTF-16 选区和组合文本，使用实际系统输入法和硬件的验证仍需单独进行。

设置 `SIMCTL_CHILD_WINDENGINE_VISIONOS_DIAGNOSTICS=1` 后用 `xcrun simctl launch --console` 启动应用，可以记录场景切换、触摸、呈现次数和音频缓冲区统计。默认关闭此诊断。
