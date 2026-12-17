# visionOS

WindEngine 使用社区版 [NativeAOT_Apple](https://github.com/YingFengTingYu/NativeAOT_Apple/releases) workload 在 Apple Vision Pro 上显示可调整大小的 UIKit 窗口。入口和平台库使用 `net11.0-visionos`，可以引用现有的 `net10.0` 游戏库。SDK 自动引用 `Microsoft.visionOS.dll`，提供 UIKit 应用入口、静态注册器和 NativeAOT 发布流程。`WindScene` 管理 Metal 视图和窗口生命周期。输入、音频、无障碍、语音和系统交互源码在 visionOS 平台目录中维护，Metal 驱动和着色器由图形层共享。

## 安装预览版

使用 Apple 芯片 Mac，准备匹配的 .NET SDK、完整 Xcode、visionOS SDK、Apple Vision Pro 模拟器运行时和 Python 3。确切版本、源码标签、下载地址和 SHA-256 记录在 [platform-toolchains.json](../../provenance/platform-toolchains.json) 的 `visionOS` 节点。预览版仍有未映射的系统接口，详见归档内的 `api/host/pending.md`。

已经在用户级 SDK 安装该版本时，直接执行 `dotnet workload list` 和 `dotnet new list visionos`，确认有一个 `visionos` workload 以及 `visionos`、`visionos-swiftui` 两个模板。若曾手动安装旧模板，先用 `dotnet new uninstall` 查看旧模板目录，再用 `dotnet new uninstall <旧模板目录>` 取消重复注册。

首次安装可以从仓库根目录使用以下命令。它会校验下载内容，在新的用户目录中创建独立 SDK，保留现有工具链。

```sh
python3 - <<'PY'
import hashlib, json, pathlib, subprocess, tempfile
pin = json.loads(pathlib.Path('provenance/platform-toolchains.json').read_text())['visionOS']
with tempfile.TemporaryDirectory() as work:
    package = pathlib.Path(work) / 'visionos.zip'
    subprocess.run(['curl', '-fL', '--retry', '3', '-o', package, pin['workload']], check=True)
    if hashlib.sha256(package.read_bytes()).hexdigest() != pin['sha256']:
        raise SystemExit('visionOS SDK checksum mismatch')
    subprocess.run(['unzip', '-q', package, '-d', work], check=True)
    bootstrap, = pathlib.Path(work).glob('*/visionos-macios/bootstrap.py')
    root = pathlib.Path.home() / '.local/share/WindEngine/visionos'
    subprocess.run(['python3', bootstrap, '--output', root], check=True)
PY
source "$HOME/.local/share/WindEngine/visionos/activate.sh"
dotnet workload install visionos --source "$VISIONOS_WORKLOAD_FEED" --skip-manifest-update
dotnet workload list
dotnet new list visionos
```

使用独立 SDK 时，每个新终端执行一次上面的 `source` 命令。切换到旧终端或系统 SDK 后，先确认 `dotnet --list-sdks` 指向预期目录。

## 模拟器发布与运行

```sh
xcrun simctl list devices available
export VISION_SIM='<Apple Vision Pro 模拟器 UDID>'
xcrun simctl bootstatus "$VISION_SIM" -b
project=samples/Hello/platforms/Hello.visionOS
dotnet publish "$project" -c Release -r visionossimulator-arm64 -o "$PWD/artifacts/visionos/Hello-sim"
xcrun simctl install "$VISION_SIM" "$PWD/artifacts/visionos/Hello-sim/Hello.visionOS.app"
xcrun simctl launch --terminate-running-process --console "$VISION_SIM" org.windengine.hello.visionos
```

日志出现 `WindEngine visionOS first frame` 后，窗口中应显示多语言字符串。也可以执行 `dotnet run --project "$project" -c Release -r visionossimulator-arm64`，由 workload 自动发布和启动应用。

| 示例 | 项目 | 应用标识 |
| --- | --- | --- |
| 多语言文字和 Emoji | [Hello](../../samples/Hello/platforms/Hello.visionOS) | `org.windengine.hello.visionos` |
| UI、资源与教程 | [UiGallery](../../samples/UiGallery/platforms/UiGallery.visionOS) | `org.windengine.uigallery.visionos` |
| GPU 动态等高线 | [ComputeShader](../../samples/ComputeShader/platforms/ComputeShader.visionOS) | `org.windengine.computeshader.visionos` |

## 接入游戏

参考 [Hello 入口](../../samples/Hello/platforms/Hello.visionOS/Hello.visionOS.csproj)，设置 `TargetFramework=net11.0-visionos` 和 `OutputType=Exe`，提供 `ApplicationId`、`ApplicationTitle` 并引用共享游戏项目。使用本地 NuGet 源时，先分别打包当前分支的 `src/WindEngine` 和 `src/platforms/WindEngine.Platforms.visionOS`，在入口项目引用同版本的 `WindEngine.Platforms.visionOS`。NuGet 会自动导入 `WindEngine.Platforms.visionOS.targets`。在仓库外使用时，直接设置目标框架和应用元数据，无需导入仓库的 `build/VisionOS.props` 和 `build/SourceApplication.targets`。只运行 `dotnet build` 会得到托管程序集。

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

发布时会在签名前合入 `Assets.car`、各语言的 `InfoPlist.strings`、`wind-assets` 和许可证。可用 `WindEngineAppTitle` 添加语言版本，详见[资源构建](../资源构建.md)。使用 `VisionOSInfoPlist` 提供额外字段，保留 SDK 默认的单场景配置和 `WindScene` 委托。使用麦克风前需要提供 `NSMicrophoneUsageDescription`，应用主动启动录音时才会请求权限。通知权限也须由应用明确请求。

## 真机构建

```sh
dotnet publish samples/Hello/platforms/Hello.visionOS -c Release -r visionos-arm64 -o "$PWD/artifacts/visionos/Hello-device"
```

默认的临时签名只适合检查构建产物。在设备上安装时，需设置与应用标识匹配的 `CodesignKey`、`CodesignProvision` 和 `CodesignEntitlements`。

## 验证范围

```sh
python3 tests/RenderEffectBlend/verify-visionos.py "$VISION_SIM" --sdk
```

脚本会核对注册器实际使用的 `Microsoft.visionOS.dll`、发布目录的程序集、场景类和应用签名。随后逐项检查混合、实例化网格与光照、计算结果、文字、MSAA 回退、ETC2 和 ASTC 像素、存档、语音枚举及清空测试应用的待发通知。已验证的模拟器将 4× MSAA 请求回退到 1×。真机的采样数和 BC 格式支持由设备能力决定。

当前只实测了模拟器窗口。真机安装、手柄、捏合操作、系统文件选择器、实际录音、通知送达与 VoiceOver 操作仍需交互验证。暂未接入沉浸式双眼渲染、ARKit 手部追踪、原始视线数据、重力传感器、手柄振动、物理键盘轮询、独占全屏或自定义系统指针。

## 独立工具链兼容路径

需要对照已有的 NativeAOT_Apple 源码构建时，使用 `dotnet msbuild "$project/Hello.visionOS.csproj" -restore -t:WindVisionOSPackage -p:Configuration=Release -p:WindVisionUseSdk=false -p:WindVisionRuntimeRoot=/absolute/path/to/NativeAOT_Apple`。指定 `WindVisionTarget=visionos-arm64` 可切换真机目标。回归脚本对应使用 `--runtime /absolute/path/to/NativeAOT_Apple`。常规 workload 发布无需源码检出。
