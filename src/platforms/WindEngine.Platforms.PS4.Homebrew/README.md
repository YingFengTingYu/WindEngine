# WindEngine.Platforms.PS4.Homebrew

社区自制软件后端，面向 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 和公开的 OpenOrbis v0.5.4。目标框架 `net11.0-openorbis`，Windows x64 构建，shadPS4 v.0.21.0 SDL 已运行，PS4 真机未验证。`dotnet publish` 默认输出包含程序、图标与资源的 OpenOrbis 自制软件 `.pkg`。

## 使用

安装 [SDK 和模板](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/releases/tag/v11.0.1-preview.4)。开发引擎时先备好 .NET 8、10、11 的引用包以及 .NET 11.0.101 SDK，然后安装社区工作负载。在 WindEngine 根目录的 PowerShell 7.3 以上终端中执行下列命令。系统工作负载可直接使用 `dotnet`。使用独立版时先运行 `. "$Sdk/activate.ps1"`，其中 `$Sdk` 为安装目录。

```powershell
$version = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
./build/pack-local.ps1 -Platforms PS4
dotnet new openorbis -n GnmDemo -o artifacts/GnmDemo
dotnet add artifacts/GnmDemo package WindEngine.Platforms.PS4.Homebrew --version $version
```

将 `Program.cs` 替换为下列代码。平台包通过 NuGet 带入 GNM 驱动。SDK 提供 C# 绑定、原生入口、AOT 编译与链接。

```csharp
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.PS4.Homebrew;

using var host = new PS4Host(services => new Demo(services),
    new PS4HostOptions { StorageDirectory = "/data/GnmDemo", MuteAudio = true });
host.Run();
Console.WriteLine("GnmDemo finished");

sealed class Demo(AppHostServices services) : Application(services)
{
    private int frames;
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(24, 47, 78));
        if (++frames == 90) RequestExit();
    }
}
```

```powershell
dotnet publish artifacts/GnmDemo -c Release -o artifacts/GnmDemo-out
& "$Sdk/run-shadps4.ps1" artifacts/GnmDemo-out/GnmDemo.pkg -Expect 'GnmDemo finished'
```

如果只需直接启动的 `eboot.bin` 和资源目录，使用 `dotnet publish artifacts/GnmDemo -p:OpenOrbisFormat=Eboot -o artifacts/GnmDemo-loose`。默认 PKG 可交给 SDK 的 `run-shadps4.ps1`。它会检查 PKG，再将新解出的 `eboot.bin` 交给 SDL 模拟器。

### 应用信息

安装相同版本的 `WindEngine.Build` 后，在入口项目设置 `<WindEngineAppPlatform>ps4</WindEngineAppPlatform>`。构建工具将 `ApplicationTitle`、`ApplicationDisplayVersion` 的主次版本和 `WindEngineAppTitle` 传给 SDK。图标沿用现有的 `WindEngineAppIconSource` 或分层配置，合成 512 × 512 PNG。显式指定的 `OpenOrbisTitle`、`OpenOrbisVersion`、`OpenOrbisIcon` 优先。请为分发的应用指定稳定的 `OpenOrbisTitleId` 和 `OpenOrbisContentId`，参见 [SDK 打包设置](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/blob/v11.0.1-preview.4/workload/README.md#发布与运行)。

独立仓库引用本地包时，将 WindEngine 的 `artifacts/packages` 目录加入 NuGet 源。源码项目的原生源导入方式可参考 [PS4Host 测试](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/PS4Host)。

## 平台行为

`PS4HostOptions` 默认使用全屏 1280 × 720、标准手柄、立体声音频和应用自己的 `/data` 目录。需要 1080p、系统存档或手柄输入文字时可以按需开启。

```csharp
var options = new PS4HostOptions
{
    OutputWidth = 1920, OutputHeight = 1080,
    LogicalWidth = 1280, LogicalHeight = 720,
    StorageDirectory = "/data/GnmDemo",
    SaveDataSlot = "Profile1",
    EnableSoftwareKeyboard = true
};
```

- [GNM 驱动](https://github.com/YingFengTingYu/WindEngine/tree/main/src/graphics/WindEngine.Graphics.Gnm)提供 720p 和 1080p 两档全屏输出。逻辑尺寸独立设置。主线程负责绘制、轮询输入、提交和翻页。其他图形后端会显式报错。
- [输入与手柄映射](https://github.com/YingFengTingYu/WindEngine/blob/main/src/platforms/WindEngine.Platforms.PS4.Homebrew/Input.md)支持四名登录用户和双马达指令。触摸板按下始终映射到 Back。触点、物理键盘、鼠标及手柄软件键盘分别通过 `MapTouchpadToScreen`、`EnableKeyboard`、`EnableMouse`、`EnableSoftwareKeyboard` 开启。模拟器可能记录软件键盘提交的文本，请勿输入密码。
- 音频通过 `SceAudioOut` 主端口提交 48 kHz、16 位立体声。`MuteAudio` 在最终提交前清零，适合自动测试。`EnableAudio = false` 可完全关闭设备。
- 启动及恢复时读取显示安全区和确认键配置。系统界面覆盖或切换至后台时，宿主会暂停游戏、停止振动、使音频静音并刷新设置，返回时等按键松开再恢复输入。可选的 `SystemEvent` 回调会接管进程级事件队列，每帧最多消费 16 个原始事件。回调期间才能使用事件数据，留空时应用可以自行读取队列。
- 平台层依赖 SDK 的 `OpenOrbis.Bindings`。部分系统服务、键鼠、输入法和存档接口使用针对 [shadPS4 v.0.21.0](https://github.com/shadps4-emu/shadPS4/tree/11557f2eb60b3b00712c8887c30852de7615d6df) 核对的 `OpenOrbis.ShadPS4` 声明。真机 ABI 和实际行为均未验证。

### 资源与存档

资源从 `/app0` 只读打开。请为每个项目指定独立的绝对路径 `StorageDirectory`，默认值为 `/data/WindEngine`。未指定 `SaveDataSlot` 时，存档和设置仍在其 `userdata` 子目录。小文件先写入临时文件，刷盘后在同一挂载点内重命名。

指定 `SaveDataSlot` 时，宿主把 `Storage.UserData` 和默认注册表放在初始登录用户的 `SceSaveData` 槽位。槽名限 1 至 31 个 ASCII 字母、数字、短横线或下划线。首次写入创建，`SaveDataBlocks` 默认 96，允许 96 至 32768，每块 32 KiB。已有槽保持原大小。每次读写串行挂载并卸载，读取不存在的存档返回 `null`，其他挂载错误会抛出异常。缓存和内容仍保存在 `StorageDirectory`。启用系统存档不会自动迁移旧文件。

模拟器测试使用独立用户目录。通过 `run-shadps4.ps1 -ProfileSource 上一次运行的user目录` 可将存档复制到另一个新的测试配置。请保持 Title ID 和槽名一致。

## 验收

在 WindEngine 旁检出与 SDK 版本匹配的 `NativeAOT_OpenOrbis`，供原生对照读取公开声明。运行脚本及精简日志见 [PS4Host 验收](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/PS4Host)。

```powershell
./tests/PS4Host/test.ps1 -Sdk $Sdk -Port ../NativeAOT_OpenOrbis -StressSeconds 120
./tests/OpenOrbisGnm/test.ps1 -NegativeControl
```

第一项会先跑原生对照，再从同一份 `PS4Host.pkg` 验证输入、实际输出的非静音 PCM、显式暂停恢复、存档跨进程读取及 GC。第二项比较原生和托管图形结果。另见 [WindFX 测试](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/OpenOrbisGnmEffects)和 [Flipside 回放](https://github.com/YingFengTingYu/FlipsideReloaded/tree/main/tests/Flipside.PS4.Replay)。
