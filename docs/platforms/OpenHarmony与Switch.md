# OpenHarmony 与 Switch

[系统工作负载 preview.4 的实测记录](../../tests/SwitchOutput/evidence.txt)使用 `-PackageVersion 0.1.0-dev.99.sdk.4`。脚本核对四个 NuGet 包的 SHA-512，运行三个原生对照和四组 C# 输出测试。Eden v0.2.1 Vulkan 的七次进程退出码均为 0。四组输出共检查 12 帧、72 个像素，以及触摸和鼠标快照、五组非法尺寸。真机与实体外设未验证。

Deko3D 没有严重诊断。EGL 的 `eglQuerySurface` 在原生探针中报告 0×0，实际尺寸由 libnx 窗口和边缘像素核对。Eden 在原生 OpenGL 三角形和两个托管 OpenGL 用例中各报告 16 次着色器解码和 3 次同步点断言，具体指令值有差异。脚本以同轮原生对照限制这两类诊断的次数，其他严重诊断会让测试失败。

[平台目录与共享游戏项目](../平台包与发布.md) · [Windows NativeAOT 发布 SDK](../../tools/WindEngine.Publish/README.md)

## OpenHarmony

### 最低版本

仓库 HAP 工程的 `compatibleSdkVersion` 为 5.0.1（API 13）。这是该示例运行环境的最低配置。开发工具使用的 `targetSdkVersion` 另外指定。[示例的构建配置](../../samples/Hello/platforms/Hello.OpenHarmony/Harmony/build-profile.json5)

### 创建与发布

**准备。** 安装 DevEco Studio、目标平台 SDK、Node.js，以及对应的 .NET SDK。准备 OpenHarmony NativeAOT 的 runtime 和交叉发布工具。按[工具链记录](../../provenance/platform-toolchains.json)使用配套的版本和发布载荷。仓库样例中的最小兼容 API 为 13，目标 API 为 26。设备 SDK、运行时的 ABI 和 DevEco 工程配置要对应。

**创建。** 游戏根目录下建立两部分。

1. `Game.OpenHarmony/Game.OpenHarmony.csproj` 使用 `net10.0`，引用 `WindEngine.Platforms.OpenHarmony` 与共享游戏项目。按样例设置 `AssemblyName=game`、`NativeLib=Shared`、`PublishAot=true`、`SelfContained=true` 和 `IlcExportUnmanagedEntrypoints=true`。托管入口导出 `wind_oh_initialize`，让它调用 `OpenHarmonyModule.Initialize` 并创建 `GameApp`。
2. 用 DevEco 新建 Stage 模型工程，比如 `Game.OpenHarmony/Harmony`。以样例的 `AppScope/app.json5`、`entry/src/main/module.json5`、EntryAbility 和页面为模板。设置应用包名、版本、图标与签名。页面创建 SURFACE 类型的 `XComponent`，用 `onLoad` 传入的会话对象创建 `WindSession`，组件卸载时关闭会话。`context.resourceDir` 用于定位安装后的资源文件。

参考 [托管入口](../../samples/Hello/platforms/Hello.OpenHarmony/Entry.cs)、[项目属性](../../samples/Hello/platforms/Hello.OpenHarmony/Hello.OpenHarmony.csproj)与 [ArkTS 页面](../../samples/Hello/platforms/Hello.OpenHarmony/Harmony/entry/src/main/ets/pages/Index.ets)。

**发布共享库并组装 HAP。** 在游戏根目录执行。以下为 ARM64 真机，路径换成已准备的 runtime、交叉发布工具与 DevEco 工程路径。保留命令两步之间的发布目录。

```powershell
dotnet publish Game.OpenHarmony/Game.OpenHarmony.csproj -c Release -r linux-musl-arm64 -p:WindOpenHarmonyPublish=true -p:OpenHarmonyDotNetRuntimePath=D:/toolchains/dotnet-ohos -p:OpenHarmonyPublishAotCrossPath=D:/toolchains/publish-aot-cross -o dist/ohos-arm64
node dist/ohos-arm64/wind/native/stage-hap.mjs --project Game.OpenHarmony/Harmony --publish dist/ohos-arm64 --abi arm64-v8a
```

第一步产出 `libgame.so`、资源目录、原生桥和 ArkTS 文件。第二步将共享库、CMake、桥接文件及 `wind-assets` 放入 DevEco 工程，资源落在 `entry/src/main/resources/resfile/wind-assets/`。随后用 DevEco 构建并签名 HAP。命令行环境可向同一条装配命令追加 `--hvigor D:/path/to/hvigorw.js` 来执行 `assembleHap`。SDK 缺少 Core Speech Kit 时，用装配选项 `--without-core-speech`，并从游戏页面省略该适配器。参考 [HAP 装配脚本](../../src/platforms/WindEngine.Platforms.OpenHarmony/native/stage-hap.mjs)。

**部署。** 生成的 HAP 在 DevEco 构建产物目录下，通常位于 `entry/build/default/outputs/default/`。选择适合测试设备的签名包。可用 DevEco 连接设备直接运行，或执行以下命令并从设备桌面打开应用。HAP 路径按构建结果替换。

```powershell
hdc list targets
hdc install Game.OpenHarmony/Harmony/entry/build/default/outputs/default/entry-default-signed.hap
```

只看到空页面时，查看设备日志中的 XComponent 加载、会话创建及 `libgame.so` 加载情况。启动目录打不开时，检查 HAP 里的 `resfile/wind-assets/`。参考 [OpenHarmony HDC 使用说明](https://github.com/openharmony/docs/blob/master/en/device-dev/subsystems/subsys-toolchain-hdc-guide.md)。

## Switch

### 最低版本

Switch 端还没有在真机上验证出统一的最低 Horizon OS 固件版本。当前发布针对仓库固定的 libnx 和渲染库。发布前在打算支持的最老固件上启动生成的 NRO 或 NSP，分别测图形、音频和存档，再填入自己的最低版本。使用系统 TLS 路径时，TLS 1.3 从 11.0.0 起。[工具链版本与校验值](../../provenance/platform-toolchains.json)

### 安装与发布

Windows x64 需要 PowerShell 7、.NET SDK 11.0.1xx x64 和支持 zstd 的 tar.exe。下载 [libnx 预编译工作负载](https://github.com/YingFengTingYu/NativeAOT_libnx/releases/download/v11.0.1-preview.4/NativeAOT.Libnx.Workload.win-x64.zip)。安装脚本创建独立的 .NET CLI，首次运行联网获取并校验开发工具。构建引擎、游戏和 NRO 均无需 Docker。

```powershell
$zip = './NativeAOT.Libnx.Workload.win-x64.zip'
if ((Get-FileHash $zip).Hash -ne '01c09e2f21ac61bec57e404df260dc7b378b347aaa417c23c908918ed3611701') {
    throw 'Workload SHA-256 mismatch'
}
Expand-Archive $zip -DestinationPath ./libnx-kit
./libnx-kit/install-workload.ps1 -Root D:/libnx/dotnet
. D:/libnx/dotnet/activate.ps1
dotnet workload list
```

独立版每次打开 PowerShell 需运行 `. D:/libnx/dotnet/activate.ps1`。也可按[系统工作负载安装步骤](https://github.com/YingFengTingYu/NativeAOT_libnx/blob/v11.0.1-preview.4/ports/libnx/README.md)安装，随后直接使用 `dotnet`。若使用引擎源码提供本地包源，在 WindEngine 根目录运行 `./build/pack-local.ps1 -Platforms Switch`。

创建 `Game.Switch.Homebrew` 项目，引用同版本的引擎平台包和游戏共享项目。工作负载自动选择 libnx 平台版本、绑定和 NativeAOT 发布目标。

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0-libnx</TargetFramework>
    <OutputType>Exe</OutputType>
    <LibnxTitle>My Game</LibnxTitle>
    <LibnxAuthor>Game Studio</LibnxAuthor>
    <LibnxVersion>1.0.0</LibnxVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine.Platforms.Switch.Homebrew" Version="0.1.0-dev.99" />
    <ProjectReference Include="../Game.Core/Game.Core.csproj" />
  </ItemGroup>
</Project>
```

工作负载从 `11.0.1-preview.3` 起允许项目在 `PropertyGroup` 中设置托管堆。默认 `LibnxGcRegionSizeMiB` 为 512，控制整个 GC 堆的虚拟地址范围。可选的 `LibnxGcHeapHardLimitMiB` 限制 GC 提交量，不能超过地址范围。两项都用十进制正整数，以 MiB 为单位。图形、系统和其他原生开销需另留空间。

例如，有大量长驻托管音频数据时可以执行以下命令。GC 会按需提交，启动时不会直接占用 1 GiB 物理内存。

```powershell
dotnet publish ./Game.Switch.Homebrew -c Release -p:LibnxGcRegionSizeMiB=1024 -p:LibnxGcHeapHardLimitMiB=768
```

在 `Program.cs` 中创建宿主即可。生命周期、输入、音频、账号存档和 TLS 服务通过 SDK 的 `Libnx.Nx` 调用。平台包将 Deko3D 渲染器与 mbedTLS 验证器交给工作负载的链接器。

```csharp
using Game.Core;
using WindEngine.Platforms.Switch.Homebrew;

using var host = new SwitchHost(
    services => new GameApp(services),
    new SwitchHostOptions("sdmc:/switch/game") { SaveMode = SwitchSaveMode.DevelopmentSd });
host.Run();
```

```powershell
dotnet publish Game.Switch.Homebrew/Game.Switch.Homebrew.csproj -c Release -o dist/switch
```

输出为 `dist/switch/Game.Switch.Homebrew.nro`。工作负载将 `wind-assets` 下的目录和 bundle 嵌入 RomFS。可以通过 `LibnxIcon` 指定 JPEG 图标，或使用 WindEngine.Build 的 Switch 图标生成流程。参考[示例入口](../../samples/Hello/platforms/Hello.Switch.Homebrew/Program.cs)、[宿主选项](../../src/platforms/WindEngine.Platforms.Switch.Homebrew/SwitchHostOptions.cs)与[链接目标](../../src/platforms/WindEngine.Platforms.Switch.Homebrew/buildTransitive/WindEngine.Platforms.Switch.Homebrew.targets)。

### 输出分辨率

`SwitchHostOptions` 默认创建 1280 × 720 的窗口和呈现缓冲区。要让 Deko3D 或 OpenGL（EGL）以 1920 × 1080 绘制，在创建宿主时同时设置 `OutputWidth` 和 `OutputHeight`。

```csharp
var options = new SwitchHostOptions("sdmc:/switch/game")
{
    SaveMode = SwitchSaveMode.DevelopmentSd,
    OutputWidth = 1920,
    OutputHeight = 1080
};
using var host = new SwitchHost(services => new GameApp(services), options);
host.Run();
```

宿主只接受这两组尺寸，其他组合会在初始化图形设备前抛出 `ArgumentOutOfRangeException`。输出尺寸在启动时确定，插拔底座不会自动切换。实际显示模式由系统和显示设备决定。

`LogicalWidth` 和 `LogicalHeight` 仍默认是 1280 × 720。按上例配置时，逻辑点 (640, 360) 显示在缓冲区的 (960, 540)。宿主先把触摸和鼠标坐标换算成输出像素，输入分发和软件光标再按同一个视口转换到逻辑坐标。

在引擎源码根目录用 PowerShell 7.3 或更高版本运行[输出测试](../../tests/SwitchOutput/test.ps1)，将路径替换成自己的 Eden CLI。脚本发布一个 NRO，为两个后端的两组尺寸分别创建独立的便携环境，检查原生窗口尺寸、三帧像素读回、模拟输入快照和无效尺寸。日志保存在 `artifacts/switch-output`。这些检查覆盖模拟器，真机输出与外设仍需验证。

```powershell
./tests/SwitchOutput/test.ps1 -EdenCli D:/tools/Eden/eden-cli.exe
```

### NSP 与账号存档

发布 NSP 时加上 `-p:LibnxFormat=Nsp`、`-p:WindSwitchApplicationId=<项目的 Title ID>` 和 `-p:WindSwitchKeysPath=<本地 prod.keys 的绝对路径>`。安装 hacBrewPack 并加入 PATH，或用 `WindSwitchNspPacker` 指定工具路径。密钥保留在项目和 RomFS 目录之外。此路径尚未完成安装和启动验证。

账号存档使用 `SwitchSaveMode.Account`，运行中的应用 ID 必须与 `WindSwitchApplicationId` 相同。ID 为 16 位十六进制，开头是 `01`，结尾是 `0000`。存档容量 `WindSwitchUserSaveBytes` 和日志容量 `WindSwitchUserSaveJournalBytes` 默认为各 1 MiB，需为 16 KiB 的正整数倍。

**HTTPS。** 资源下载默认使用宿主的 HTTPS 客户端。调用 `Storage.OpenContentAsync` 时可省略 `client` 参数。应用自己的 API 请求可以通过 `SwitchHttp.CreateClient()` 创建独立客户端。传输使用 HTTP/1.1、libnx TLS 和域名校验，并用固定的 Mozilla 根证书包和 Mbed TLS 独立校验证书链。可传入 `allowAutoRedirect: false` 关闭跟随跳转。

**部署。** 在已可运行 NRO 的测试设备上，将生成的 NRO 放到 SD 卡的 `switch/game/` 目录，用完整应用模式启动。验证窗口呈现、手柄、声音以及资源加载；使用账号存档时，再退出并重新启动以确认写入。也可用能直接加载 NRO 的模拟器检查启动，真机存档和后端行为需在实际设备上验证。
