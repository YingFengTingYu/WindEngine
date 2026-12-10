# OpenHarmony 与 Switch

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

Switch 端还没有在真机上验证出统一的最低 Horizon OS 固件版本。当前发布针对仓库固定的 libnx 和渲染库。发布前在打算支持的最老固件上启动生成的 NRO 或 NSP，分别测图形、音频和存档，再填入自己的最低版本。使用系统 TLS 路径时，TLS 1.3 从 11.0.0 起。[工具链与现有验证记录](../../tools/WindEngine.Publish/README.md#验证范围)

### 创建与发布

**创建。** 新建 `Game.Switch`，用 `net10.0`、`OutputType=Library`，引用 `WindEngine.Platforms.Switch` 与共享项目。入口由原生宿主调用，导出 `wind_switch_main`。下面的路径供开发时存储日志或测试数据，改成游戏自己的目录。

```csharp
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Game.Core;
using WindEngine.Platforms.Switch;

public static class SwitchEntry
{
    [UnmanagedCallersOnly(EntryPoint = "wind_switch_main", CallConvs = [typeof(CallConvCdecl)])]
    public static int Run()
    {
        using var host = new SwitchHost(
            services => new GameApp(services),
            new SwitchHostOptions("sdmc:/switch/game") { SaveMode = SwitchSaveMode.DevelopmentSd });
        host.Run();
        return 0;
    }
}
```

在游戏项目设置 `WindSwitchTitle`、`WindSwitchAuthor`、`WindSwitchPackageVersion` 和可选的 `WindSwitchIcon`。按账号存档发布时，使用 `SwitchSaveMode.Account`，并设置应用 ID、存档容量及 journal 属性。参考 [示例入口](../../samples/Hello/platforms/Hello.Switch/Program.cs)、[宿主选项](../../src/platforms/WindEngine.Platforms.Switch/SwitchHostOptions.cs)与[打包目标](../../src/platforms/WindEngine.Platforms.Switch/buildTransitive/WindEngine.Platforms.Switch.targets)。

**Windows x64 发布。** NuGet 源提供 `WindEngine.Platforms.Switch` 和配套的 `WindEngine.Publish.switch-arm64` 发布 SDK。由入口项目选择 SDK 并生成 NRO。

```powershell
dotnet publish Game.Switch/Game.Switch.csproj -c Release -o dist/switch
```

输出为 `dist/switch/Game.Switch.nro`，文件名取自 `AssemblyName`。

**Linux 发布。** 安装 devkitPro/libnx、Mesa EGL/OpenGL、deko3d。设置 `DEVKITPRO`，准备与[工具链记录](../../provenance/platform-toolchains.json)对应的 libnx NativeAOT checkout 与构建载荷。项目使用下面的 MSBuild 目标。

```sh
dotnet msbuild Game.Switch/Game.Switch.csproj -restore -t:WindSwitchPackage \
  -p:Configuration=Release -p:WindSwitchPublish=true \
  -p:LibnxRuntimeRoot=/path/to/libnx-runtime -p:WindSwitchOutput="$PWD/dist/switch"
```

Linux 脚本输出 `dist/switch/application.nro`。两条发布流程都将 `wind-assets` 嵌入只读 RomFS，应用运行时通过目录定位 bundle。

**选用 NSP。** 不指定 `WindSwitchPackageFormat` 时生成 NRO。发布完整自制应用时，在 Windows 的 `dotnet publish` 或 Linux 的 `WindSwitchPackage` 命令上加 `-p:WindSwitchPackageFormat=Nsp`、`-p:WindSwitchApplicationId=<项目的 Title ID>` 和 `-p:WindSwitchKeysPath=<本地 prod.keys 的绝对路径>`。Title ID 使用 `01` 开头、`0000` 结尾的 16 位十六进制应用 ID，并在更新时沿用。安装 hacBrewPack 并加入 PATH，也可用 `WindSwitchNspPacker` 指定工具路径。

NSP 将 NSO、应用元数据和资源封成可从 HOME 启动的完整自制应用。封包工具直接读取调用方提供的明文 keyset 文件。keyset 放在项目和游戏 RomFS 之外。两条发布路径分别生成 `<AssemblyName>.nsp` 和 `application.nsp`，使用支持自制应用的环境安装验收。

**HTTPS。** 资源下载默认使用宿主的 HTTPS 客户端。调用 `Storage.OpenContentAsync` 时可省略 `client` 参数。应用自己的 API 请求可以通过 `SwitchHttp.CreateClient()` 创建独立客户端。传输使用 HTTP/1.1、libnx TLS 和域名校验，并用固定的 Mozilla 根证书包和 Mbed TLS 独立校验证书链。可传入 `allowAutoRedirect: false` 关闭跟随跳转。

**部署。** 在已可运行 NRO 的测试设备上，将生成的 NRO 放到 SD 卡的 `switch/game/` 目录，用完整应用模式启动。验证窗口呈现、手柄、声音以及资源加载；使用账号存档时，再退出并重新启动以确认写入。也可用能直接加载 NRO 的模拟器检查启动，真机存档和后端行为需在实际设备上验证。
