# 使用 Unity 构建 Windows Player

Windows x64 示例位于 `samples/Hello.Unity`，使用 Unity 7000.0.0a22、CoreCLR 和 Direct3D 11。游戏程序集面向 `net10.0`。Unity 工程通过本地 UPM 包引用 `src/platforms/WindEngine.Platforms.Unity`。

## 运行示例

在仓库根目录使用 PowerShell 7 执行：

```powershell
./samples/Hello.Unity/publish.ps1 -Verify
```

脚本按 `ProjectVersion.txt` 从 Unity Hub 的标准安装目录查找编辑器。其他位置可传 `-UnityEditor 'D:/Unity/Editor/Unity.exe'`。发布结果在 `artifacts/unity-player/`，分发时保留整个目录。直接启动 `Hello.exe` 可以查看示例。`-Verify` 会另行启动独立 Player，在摄像机输出的 GPU 纹理上检查字形、上下两行纹素、背景和 Spine 双色着色。构建和运行日志分别为 `artifacts/unity-win-build.log` 和 `artifacts/unity-win-smoke.log`。

在编辑器内开发时，先执行 `./build/prepare-unity.ps1`，再打开示例工程的 `Assets/Hello.unity` 并进入 Play Mode。修改游戏程序集或内容后重新执行准备脚本。修改 UPM 宿主或 Unity Shader 后由 Unity 导入。

## 接入自己的游戏

1. 游戏类库继续引用 WindEngine 及所需模块。在 Unity 工程的 Package Manager 中从磁盘选择宿主的 `package.json`。
2. 派生 `WindEngineHost`，在 `CreateGame(AppHostServices)` 中创建游戏 App，覆盖 `LogicalWidth` 和 `LogicalHeight` 指定画布尺寸。将宿主挂在游戏摄像机上，保留一个 AudioListener。图形设置中选择通过 **Create → Rendering → WindEngine Player Pipeline** 创建的管线资源。
3. 执行 `./build/prepare-unity.ps1 -GameProject <游戏类库.csproj> -UnityProject <Unity工程目录>`。使用包含本宿主接口的 WindEngine 核心版本。脚本将托管依赖放入专用的 `Assets/Plugins/WindEngine`，将资源产物写入 `BuildData`。游戏额外依赖的原生插件应使用目标平台的 Unity 插件导入设置。
4. 在 Windows Build Profile 中选择 x64 和 CoreCLR，将启动场景加入构建。宿主的构建回调把 `BuildData/Game.content` 加入 Player 的 `StreamingAssets/WindEngine/`。编辑器直接读 `BuildData/wind-assets/`。游戏通过原有的 catalog 名称挂载资源。

## GPU 绘制和效果

宿主把 WindEngine 的三角形、颜色和 UV 提交给 Unity Mesh，按纹理、绘制模式和效果切换批次。专用渲染管线把游戏帧呈现到摄像机。RGBA、BGRA 以及设备支持的 BC1、BC3、BC7 可以按 mip 上传。资源纹理上传完成后可释放 Unity 的 CPU 副本。动态字形图集保留可写像素。

自定义效果继续以 `.windfx` 描述参数、technique 和 pass。给每个需要在 Unity 执行的 pass 提供一个 Shader 资产，放在游戏或模块的以下位置，名称和大小写与 WindFX 声明一致：

```text
Resources/WindEngine/Effects/<效果名>/<technique名>/<pass名>.shader
```

Spine 的 `SpineTwoColor/Default/TwoColor.shader` 提供了完整示例。顶点和投影使用包内的 `WindBatch.hlsl`。片元阶段采样预乘纹理 `_MainTex`，常量从 `_WindConstants` 的 16 个 float4 中按 WindFX 打包布局读取。Shader 的混合属性遵循示例，以便同一效果响应游戏的绘制模式。Unity 在构建时为所选 GPU API 编译 Shader。若效果没有可用技术，宿主在加载时报告效果名称。

构建 Player 时，宿主扫描待发布的 `BuildData/Game.content`，逐个检查所有声明了着色器的 WindFX pass。缺失时 Unity Console 和构建日志会显示资源 ID、catalog、bundle 和应补齐的 Shader 路径。构建继续，示例发布脚本也会在终端显示该警告。准备好资源后，可以在编辑器选择 **WindEngine → Check Effect Shaders** 手动检查。

## 当前范围

这个宿主实现了 Windows 桌面的 2D 绘制、纹理和离屏目标、键鼠输入、桌面文本输入、立体声 PCM 输出及本地存储。手柄、视频、三维模型绘制和其他平台的 Player 尚待接入或验证。Windows 隐藏窗口的像素检查使用同一呈现 pass 的摄像机目标。它覆盖 GPU 输出，不测显示器呈现时序、端到端音频延迟或进程内存。

宿主通过 `OpenInstallation()` 选择只读 `IAssetStorage`，并负责在 App 退出后释放它。未来接入 APK 内资源或浏览器缓存时，可从此处提供相应的存储实现。存档、缓存和下载内容使用独立的 `GameStorage`。
