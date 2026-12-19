# Windows.Legacy

这个实验宿主面向 Windows 上的 .NET Framework 3.5。WinForms 负责窗口、键鼠和消息循环，默认用 Direct3D9 绘制。宿主编译成 AnyCPU，应用程序选择 x86 或 x64。

x86 和 x64 均可传入 `GraphicsBackend.Direct3D10`，使用独立的 [D3D10 / 10.1 驱动](../../../docs/wiki/图形后端.md#windenginegraphicsdirect3d10)。设备按运行库和硬件能力协商 FL 10.1 至 9.1。FL 9.x 的自定义效果需附带 `sm_4_0_level_9_1` 或适用的 `sm_4_0_level_9_3` 变体。

在 x86 或 x64 进程上都可以通过构造函数选择桌面 OpenGL。宿主通过 WGL 创建上下文，优先使用可编程路径。旧设备最低支持 OpenGL 1.1 固定管线 2D。通过 `host.Context.Capabilities` 查询实际能力，缺少 FBO 时直接向窗口绘制。

```csharp
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows.Legacy;

using var host = new WindowsLegacyHost("Game", 800, 600, GraphicsBackend.OpenGL);
```

在 .NET Framework 3.5 中直接绘制网格时，从 `host.Context.GraphicsDriver` 取得 `D3D10GraphicsDriver`，用局部变量和 `ref` 传递矩阵。ILBackport 转换后，旧版 C# 调用方无法直接使用 `IStaticMeshDevice` 上带 `in` 的签名。参见[网格读回测试](../../../tests/WindowsLegacySmoke/Program.cs)。

传入 `GraphicsBackend.Auto` 时依次尝试 Direct3D10、Direct3D9、[Direct3D8](../../../docs/wiki/图形后端.md#windenginegraphicsdirect3d8) 和 OpenGL。x64 进程跳过 Direct3D8，显式指定它时构造函数抛出 `PlatformNotSupportedException`。显式选择 OpenGL 时不会切到 Direct3D。[WindowsLegacySmoke](../../../tests/WindowsLegacySmoke/Test-Desktop.ps1) 通过 `--opengl --fixed` 对当前测试窗口强制使用固定管线。

老设备部署前要检查 `host.Context.Capabilities.Textures.MaxSize`。例如设备上限为 1024 时，可在资源清单设置 `maxTextureSize` 为 1024，并限制图集的 `maxSize`。单张精灵本身超限时还需缩小或切分，单独减小图集页面无法解决。缺少边缘钳制扩展的 OpenGL 1.1 使用最近邻采样，避免放大时边缘变暗。

## 从源码构建

在构建机上安装 .NET 10 SDK、.NET Framework 3.5 及其引用程序集。运行窗口测试还需要可用的交互式桌面、Direct3D 9 设备和默认音频输出。目标机器无需 .NET 10 SDK。当前宿主没有独立的 NuGet 包，也没有加入跨平台解决方案的默认构建。

构建时从 NuGet 还原 [ILBackport.Build 0.1.0-preview.22](https://www.nuget.org/packages/ILBackport.Build/0.1.0-preview.22)。无需签出降级器源码。在 64 位 Windows 上用 PowerShell 7 从 WindEngine 根目录运行以下命令。

```powershell
dotnet build src/platforms/WindEngine.Platforms.Windows.Legacy -c Release
pwsh ./tests/WindowsLegacySmoke/Test-Desktop.ps1
```

给测试脚本加 `-D3D10Levels` 会在 x86 和 x64 下分别强制 D3D10.1 的五个等级，并单测原生 D3D10.0。脚本用 `--effect-target d3d10` 构建[七份图形特效](../../../tests/RenderEffectBlend/GraphicsEffects.pack.json)。每个等级均验证参数、采样、混色和实例化网格的像素，FL 9.3 及以上还会读回两个颜色目标。该选项需要支持全部等级的设备。默认测试只运行自动协商选出的 D3D10 等级。

测试分别构建 32 位和 64 位可执行程序，检查 DLL 的位数标记，在 CLR 2 启动窗口。它会解码 PNG、向自身窗口发送键鼠消息、从工作线程调用渲染线程、改变窗口大小，画带透明叠色的纹理，读取像素，并检查取消关闭和绘制异常后的资源释放。应用模式还测试视口变化、JSON 设置读写及退出清理。

OpenGL 测试分别使用默认上下文和强制固定管线，在交换缓冲前检查窗口像素。系统提供双缓冲通用软件像素格式时，还会验证 OpenGL 1.1 的客户端数组、非二次幂纹理补齐和无 FBO 的窗口绘制。

## 创建应用

在仓库 `tests` 目录下新建一个项目目录，使用下面的项目文件。放在别处时调整导入路径。

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net35</TargetFramework>
        <OutputType>WinExe</OutputType>
        <ImplicitUsings>disable</ImplicitUsings>
    </PropertyGroup>
    <Import Project="../../src/platforms/WindEngine.Platforms.Windows.Legacy/Windows.Legacy.targets" />
</Project>
```

```csharp
using System;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Platforms.Windows.Legacy;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var host = new WindowsLegacyHost("WindEngine", 640, 384);
        host.UpdateFrame += step =>
        {
            if (!host.Input.GetKeyboardState().IsKeyUp(KeyCode.Escape))
                host.Exit();
        };
        host.DrawFrame += graphics =>
        {
            graphics.Clear(new Color(16, 32, 48));
            graphics.Color = new Color(50, 200, 212);
            graphics.FillRect(80, 64, 160, 96);
        };
        host.Run();
    }
}
```

在同一 STA 线程上创建窗口并运行。可以在 `Initialize` 中通过 `host.Context` 创建纹理、加载资源，在 `Shutdown` 中释放它们。固定步长更新使用 `FrameScheduler`，每次更新末尾清除未消费的输入事件。需要捕获短按时在 `UpdateFrame` 中轮询 `TryDequeueInputEvent`。窗口失焦时释放按键并产生重置事件。调用 `Exit()` 会在当前回调结束后请求关闭。

## 应用图标

入口项目通过 `PackageReference` 引用对应版本的 `WindEngine.Build`，并设置 `PrivateAssets="all"`。设置 `WindEngineAppIconSource` 指向一张图片，或同时提供 `WindEngineAppIconBackground` 和 `WindEngineAppIconForeground`。在这些设置之后导入 `Windows.Legacy.targets`，平台默认选择 `windows`。WindPack 在构建时生成多尺寸 ICO，编译器把图标嵌入 EXE。窗口默认使用 EXE 图标，本地应用无需另带 ICO。若要覆盖图标，可设置窗体的 `Icon` 属性并自行管理替换图标的生命周期。

## 运行引擎应用

继承 `WindEngine.App.Application` 的游戏可以直接把构造函数交给宿主。下面的 `MyGame` 代表自己的游戏类，构造函数接收 `AppHostServices` 并调用基类构造函数。

```csharp
using System;
using System.IO;
using WindEngine.App.Storage;
using WindEngine.Platforms.Windows.Legacy;

static class Program
{
    [STAThread]
    static void Main()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyGame");
        using var window = new WindowsLegacyHost("My Game", 800, 480);
        window.Run(services => new MyGame(services), GameStorage.InDirectory(root));
    }
}
```

应用模式由游戏自身的调度器决定更新步长。窗口传递实际耗时、激活状态、初始逻辑尺寸和当前像素尺寸。使用应用的 `OnInitialize`、`OnUpdate`、`OnDraw` 和 `OnDispose`，请勿再注册窗口的 `UpdateFrame` 和 `DrawFrame`。应用可以调用 `RequestExit()`。宿主在呈现前触发 `BeforePresent`，此时可读取尚未丢弃的后缓冲。

默认使用系统 waveOut 输出 44.1 kHz 立体声 PCM。引擎负责后台解码、混音与限幅。打开设备失败或输出线程故障会向宿主报告错误。无音频设备时用 `window.Run(factory, storage, enableAudio: false)`，游戏须支持 `Audio` 为空。普通 `Run()` 绘图模式不打开设备。

窗口支持键鼠、文本剪贴板、系统光标和带热点的自定义 PNG 光标。WinExe 默认使用系统 DPI 感知清单，项目可通过 `ApplicationManifest` 覆盖。通过 `Application.Interaction` 使用系统打开与另存为对话框、打开 HTTP(S) 链接和显示异常。对话框由宿主窗口持有，文件保存沿用引擎的临时文件替换流程。应用设置使用存档目录下的 `userdata/settings.json`。

构建时从 `wind-assets` 读取引擎和游戏的 catalog 与 bundle。入口项目使用 `WindEngine.Build` 发布桌面内容时，可将这些资源合并到 `Game.content`。运行时优先从 EXE 旁的归档读取，测试新版资源时应避免在开发目录残留旧的归档。

## 接入已有的 .NET 10 游戏

在 net35 入口中导入 `Windows.Legacy.targets`，等待 `ResolveProjectReferences` 完成。此时 `$(WindEngineLegacyLibraries)` 指向这次构建的 Core、D3D9 和兼容库。用单独的 `--artifacts-path` 构建游戏，给现代项目设置 `ILBackportTarget=net35` 和 `ILBackportAllowUnsafe=true`，通过 `ILBackportSupport` 传入转换配置引用的配套 DLL。入口只引用降级后的游戏 DLL，部署整个输出目录，包括配置、资源和许可证。

## 转换范围

- 构建只在隔离的 `artifacts/windows-legacy` 目录启用降级。先生成桌面互操作辅助库，再构建 .NET 10 Core、Direct3D9、Direct3D8 和桌面 OpenGL。用还原得到的 StbImageSharp 和 StbTrueTypeSharp 原版 DLL 执行转换。应用只引用 net35 产物。常规引擎构建不会导入这些转换设置。
- 即使应用和宿主选择 Debug，隔离的转换输入和辅助库仍使用 Release。Debug 下 `ClipTriangles` 复用了 Span 临时变量，当前降级器无法证明这种内联数组访问可以安全地改写。
- Core 包含应用框架、资源、字体、纹理解码、Markdown 和音频。`ResourceManager` 通过降级的 ZstdSharp.Port 0.8.8 读取原版目录和 bundle。桌面转换直接采用现代构建还原的 net9.0 DLL，按 CLR 2 的能力保留标量路径。现代程序仍运行原版硬件加速路径。更新包版本时要复核编码方法的 CLR 2 x64 JIT 优化例外。
- 构建转换 NLayer、Markdig、System.Text.Json 和 System.IO.Pipelines 等原库。后两者保留 net462 版本的全部方法，System.Memory 4.6.3 保留共享类型以外的公开 API 及其依赖。Span、Memory 等共享类型由 Legacy.dll 提供。已验证 JSON DOM、源生成元数据、简单对象反射序列化、异步流和管道往返。其他反射场景和自定义转换器仍需逐项测试。
- `InferNativeInlineBorrows` 按 IL 自动检查同步借用。转换报告的 `InlineBorrows` 列出借用点、追踪的调用参数和返回的别名。借用链中出现无法验证的地址保存或外部调用时构建失败。
- Core 启用 `LowerSpanReturns`。降级后的 56 个内联数组方法和一个通用只读视图方法保留名称，返回托管引用，长度通过 out 参数传出。现代调用方随库转换时可使用已验证的下标、切片、长度、判空及直接转交模式。直接编写 net35 代码可用 `ref var first = ref vertices.AsSpan(out int length)`，只读版返回 `ref readonly`。这些方法的二进制签名有变化。局部变量逃逸、未经验证的转交和裸指针捕获会导致转换失败。
- CLR 2 保留受支持的原生指针、栈分配和 Direct3D COM 调用。仅使用可信输入和匹配版本的辅助库。桌面支持代码从系统目录装载所选的 `d3d9.dll`、`d3d8.dll` 或 `opengl32.dll`。OpenGL 入口使用 Winapi 委托，带行距的回读使用引擎原版解码器。
- 支持最多四个 XInput 手柄，使用系统目录中的 XInput 1.4、1.3 或 9.1.0。保持设备槽位，断开或失焦时停止震动。没有 XInput 时仍可用键鼠。未接入 DirectInput 和厂商 HID 驱动。
- 在支持 `WM_TOUCH` 的系统上接收多点触摸并过滤触摸产生的兼容鼠标消息。注册失败时保留系统的鼠标模拟。
- 文本输入使用 IMM32 读取预编辑与上屏文本，按引擎提供的光标位置请求候选窗定位。输入法可能自行选择显示位置。窗口测试用合成消息和模拟预编辑数据检查事件顺序，未覆盖具体输入法的候选窗。
- 3D、着色器常量、MSAA 和设备丢失后的恢复尚未验证。
