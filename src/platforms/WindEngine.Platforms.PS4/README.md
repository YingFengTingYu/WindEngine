# WindEngine.Platforms.PS4

社区自制软件后端，面向 [NativeAOT_OpenOrbis](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis) 和公开的 OpenOrbis v0.5.4。目标框架 `net11.0-openorbis`，Windows x64 构建，shadPS4 v.0.21.0 SDL 已运行，PS4 真机未验证。`dotnet publish` 默认输出包含程序、图标与资源的 OpenOrbis 自制软件 `.pkg`。

## 使用

安装 [SDK 和模板](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/releases/tag/v11.0.1-preview.2)。开发引擎时先备好 .NET 8、10、11 的引用包以及 .NET 11.0.101 SDK，然后安装社区工作负载。在 WindEngine 根目录的 PowerShell 7.3 以上终端中执行下列命令。示例中的 `$Sdk` 为安装目录。

```powershell
. "$Sdk/activate.ps1"
$version = '0.1.0-dev.99.ps4.5'
./build/pack-local.ps1 -Platforms PS4 -Version $version
dotnet new openorbis -n GnmDemo -o artifacts/GnmDemo
dotnet add artifacts/GnmDemo package WindEngine.Platforms.PS4 --version $version
```

将 `Program.cs` 替换为下列代码。平台包通过 NuGet 带入 GNM 驱动。SDK 提供 C# 绑定、原生入口、AOT 编译与链接。

```csharp
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.PS4;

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

安装相同版本的 `WindEngine.Build` 后，在入口项目设置 `<WindEngineAppPlatform>ps4</WindEngineAppPlatform>`。构建工具将 `ApplicationTitle`、`ApplicationDisplayVersion` 的主次版本和 `WindEngineAppTitle` 传给 SDK。图标沿用现有的 `WindEngineAppIconSource` 或分层配置，合成 512 × 512 PNG。显式指定的 `OpenOrbisTitle`、`OpenOrbisVersion`、`OpenOrbisIcon` 优先。请为分发的应用指定稳定的 `OpenOrbisTitleId` 和 `OpenOrbisContentId`，参见 [SDK 打包设置](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/blob/v11.0.1-preview.2/workload/README.md#发布与运行)。

独立仓库引用本地包时，将 WindEngine 的 `artifacts/packages` 目录加入 NuGet 源。源码项目的原生源导入方式可参考 [PS4Host 测试](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/PS4Host)。

## 平台行为

- 使用 [GNM 驱动](https://github.com/YingFengTingYu/WindEngine/tree/main/src/graphics/WindEngine.Graphics.Gnm)，固定全屏 1280 × 720 双缓冲。主线程负责绘制、轮询输入、提交和翻页。可配置逻辑分辨率。支持 2D 批绘、离屏纹理、局部上传、读回和有限的精灵 WindFX。其他图形后端会显式报错。
- [手柄映射](https://github.com/YingFengTingYu/WindEngine/blob/main/src/platforms/WindEngine.Platforms.PS4/Input.md)使用已登录用户的标准手柄。模拟器验证了第一个虚拟手柄及合成输入，未验证物理手柄和四人同时接入。无触屏、鼠标、键盘或振动支持。系统状态只使用已核对的前缀。
- 音频经 `SceAudioOut` 主端口提交 48 kHz、16 位立体声。测试中在真实混音结束后将输出静音，验证了直接音源、音乐总线、暂停、恢复、重新打开和关闭。未做听感测试。
- 只读资源从 `/app0` 打开，应用数据默认使用 `/data/WindEngine`。应用应指定独立目录。小文件先写入同目录的暂存文件，刷盘再重命名。只验证模拟器可写挂载，不依赖系统 SaveData 服务。正式应用需自行确定挂载可用性和持久性。测试脚本使用独立配置目录。
- 目前只验收离线场景。底层 SDK 对不支持的动态加载、安全随机、联网和部分文件操作返回明确错误。

## 验收

```powershell
./tests/PS4Host/test.ps1 -Sdk $Sdk
./tests/OpenOrbisGnm/test.ps1 -NegativeControl
```

第一项先跑原生手柄和静音音频对照，再从 [PS4Host.pkg 的解包结果](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/PS4Host/evidence/pkg)检查 C# 输入、音频、主循环、存档和后台 GC。第二项对照原生和托管帧，验证 61 / 72 个采样、三次翻页以及关闭读回的失败用例。独立 WindFX 测试使用外部五遍着色器样本，详见 [OpenOrbisGnmEffects](https://github.com/YingFengTingYu/WindEngine/tree/main/tests/OpenOrbisGnmEffects)。Flipside 的主机项目和回放工具见 [FlipsideReloaded](https://github.com/YingFengTingYu/FlipsideReloaded/tree/main/tests/Flipside.PS4.Replay)。
