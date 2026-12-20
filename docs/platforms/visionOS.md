# visionOS

`WindEngine.Platforms.visionOS` 在 Apple Vision Pro 上创建一个可调整大小的 UIKit 窗口。入口项目使用 `net11.0-visionos`，可以引用 `net10.0` 游戏库。平台宿主通过 `Microsoft.visionOS.dll` 调用系统 API。宿主通过原生句柄把设备和视图交给通用的 `net10.0` 包 `WindEngine.Graphics.Metal`。

## 环境

使用 Apple 芯片 Mac、Xcode 27.2（含 visionOS SDK）、arm64 .NET SDK 11.0.100 和 Python 3.9 及以上版本。模拟器测试还需要 Apple Vision Pro 运行时。

本版使用 [NativeAOT_Apple 27.2.294 Preview 1](https://github.com/YingFengTingYu/NativeAOT_Apple/releases/tag/visionos-27.2.294-preview.1) 社区预览版。平台依赖该版的程序集注册、Audio Queue 和 Metal 绑定。[工具链清单](../../provenance/platform-toolchains.json) 记录了发布标签、两个仓库的提交、离线包及平台 DLL 的 SHA-256。

在新目录下载并校验安装脚本。脚本会校验 ZIP 并创建独立 CLI。离线安装时把 Release 中的原始 ZIP 放在脚本旁边，跳过下载命令。新终端只需重新运行 `source`。

```sh
curl -fL --retry 3 -O https://github.com/YingFengTingYu/NativeAOT_Apple/releases/download/visionos-27.2.294-preview.1/install-visionos.sh
echo '752e9feb1baf410503ad20f23090449a7ee45798bac40521a6a02e1be925aeed  install-visionos.sh' | shasum -a 256 -c - &&
  bash ./install-visionos.sh
source "$HOME/.local/share/NativeAOT_Apple/visionos-27.2.294/activate.sh"
dotnet workload list
dotnet new list visionos
```

## 模拟器

从 WindEngine 仓库根目录运行。将 `VISION_SIM` 设置为已启动的模拟器 UDID。模拟器用 `dotnet build` 生成带临时签名的 `.app`。从 27.2.294 起，`dotnet publish` 只接受真机目标。

```sh
xcrun simctl list devices booted
project=samples/Hello/platforms/Hello.visionOS
dotnet build "$project/Hello.visionOS.csproj" -c Release -r visionossimulator-arm64
xcrun simctl install "$VISION_SIM" "$project/bin/Release/net11.0-visionos/visionossimulator-arm64/Hello.visionOS.app"
xcrun simctl launch --terminate-running-process --console-pty "$VISION_SIM" org.windengine.hello.visionos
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
    new VisionOSHostOptions { Width = 960, Height = 540, EnableAudio = true, MaxFramesPerSecond = 60 });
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

## 真机发布

工作负载默认开启签名。要发布可用于已注册设备的开发包，请配置匹配应用标识的签名身份、描述文件路径和权限文件路径。下例使用引擎属性，也可以直接设置 SDK 的 `CodesignKey`、`CodesignProvision` 和 `CodesignEntitlements`。

```sh
project=samples/Hello/platforms/Hello.visionOS
dotnet publish "$project/Hello.visionOS.csproj" -c Release -r visionos-arm64 -o artifacts/visionos-device \
  -p:WindVisionSigningIdentity="$SIGNING_IDENTITY" \
  -p:WindVisionProvisioningProfile="$PROFILE_PATH" \
  -p:WindVisionEntitlements="$ENTITLEMENTS_PATH"
```

没有签名材料时可显式关闭签名。生成的 IPA 需要签名后才能安装。

```sh
dotnet publish samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj -c Release -r visionos-arm64 -p:EnableCodeSigning=false -o artifacts/visionos-device
```

发布目录 `artifacts/visionos-device` 默认包含 `Hello.visionOS.ipa` 和 `Hello.visionOS.app.dSYM`。IPA 内的应用位于 `Payload/Hello.visionOS.app`。构建后的 `.app` 保留在项目的 `bin/Release/net11.0-visionos/visionos-arm64/` 下。只需要应用目录时用 `dotnet build`，也可以用 `-p:BuildIpa=false` 跳过发布 IPA。

配置 `WindEngineAppPlatform=visionos` 和图标后，资源脚本通过 Xcode actool 编译分层图标。工作负载负责链接、打包和签名。

## 验证

```sh
python3 tests/RenderEffectBlend/verify-visionos.py "$VISION_SIM" --sdk
```

测试会先核对工具链清单中的工作负载版本和平台 DLL 校验值，再检查编译器引用的 SDK、发布清单中的注册器和回调、场景配置以及签名，再在模拟器运行渲染、计算、文字、MSAA、纹理、系统服务和文本编辑用例。程序化编辑测试覆盖 UTF-16 选区和组合文本，使用实际系统输入法和硬件的验证仍需单独进行。

场景切换、触摸、呈现次数和音频缓冲区统计默认关闭。创建宿主时传入 `new VisionOSHostOptions { EnableDiagnostics = true }` 可为该实例启用记录。还可通过 `VisionOSHostOptions.Metal` 单独配置[驱动统计和版本限制](../wiki/图形后端.md#windenginegraphicsmetal)。

验证脚本只为系统服务用例传入 `--diagnostics` 并检查首帧的音频统计。手动复跑已安装的测试程序可用以下命令。

```sh
xcrun simctl launch --terminate-running-process --console-pty "$VISION_SIM" \
  org.windengine.tests.rendereffectblend --services --diagnostics
```
