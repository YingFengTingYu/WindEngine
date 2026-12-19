# PlayStation Vita

早期实验包曾出现一次无效读取，原因尚未定位。系统 dev.3 的最终包又在同一配置中启动了 16 次，所有应用和模拟器退出码均为 0，四组像素、映射字节、释放与回退结果逐次一致。复测使用已通过安装校验的 WIND00001，每轮核对 `portable/fs/ux0/app/WIND00001/eboot.bin` 的 SHA-256 后，以 `--frontend sdl -l 1 -r WIND00001` 启动 Vita3K。每轮保存新的 `portable/vita3k.log`，检查同一验证标识的入口与退出、各项 `GXM MSAA` 输出、应用退出码及无效访问诊断。见[回归记录](../../tests/VitaGxm/evidence/system-dev.3.txt)。

WindEngine.Platforms.Vita.Homebrew 与 WindEngine.Graphics.Gxm 分包，均使用 net11.0-vita。图形包只依赖引擎核心和 Vita 工作负载，平台包默认引用 GXM，并可注册其他图形驱动。SDK 使用与 NativeAOT_libnx 同起点的 [NativeAOT_vita](https://github.com/YingFengTingYu/NativeAOT_vita/tree/codex/vita)。

## 在 Windows x64 项目中使用

以下步骤使用 [NativeAOT_vita 11.0.1-dev.3 预发行版](https://github.com/YingFengTingYu/NativeAOT_vita/releases/tag/vita-v11.0.1-dev.3)。升级后请重新生成 VPK。Full 运行时的 [`Vita.NativeThread.EnableCallbacks()`](https://github.com/YingFengTingYu/NativeAOT_vita/blob/vita-v11.0.1-dev.3/ports/vita/docs/threading.md) 允许普通原生用户线程进入托管代码。线程须有足够的栈、允许阻塞，并在原线程收到内核退出通知。请勿在 GXM、实时音频或任意系统回调线程上使用。

1. 在 Windows x64 安装 .NET SDK 11.0.101。按[安装说明](https://github.com/YingFengTingYu/NativeAOT_vita/tree/codex/vita) 校验并执行预发行版的 `./install-vita.ps1 -System`。新终端用 `dotnet new vita` 创建项目，设置自己的 VitaTitleId。
2. 版本跟随仓库的 `Directory.Build.props`，与其他平台共用同一版本，不追加平台后缀。在引擎仓库执行 `./build/pack-local.ps1 -Platforms Vita`，把 `artifacts/packages` 加到项目 NuGet 源。四个包使用相同版本号，保留 `.nupkg` 格式。
3. 引用同版本 WindEngine.Build 和 WindEngine.Platforms.Vita.Homebrew。按 [Flipside](https://github.com/YingFengTingYu/FlipsideReloaded/tree/main/platforms/Flipside.Vita.Homebrew) 的方式使用 VitaHost。图形层也可独立引用 WindEngine.Graphics.Gxm。
4. 将 WindFX 的 Slang 源码和描述放在资源清单旁。项目使用 WindResource 包含清单。见下方的自动编译示例。
5. `dotnet publish -c Release` 输出 bin/Release/net11.0-vita/publish 下的 VPK。使用 `dotnet run -c Release "-p:Vita3KPath=$exe"` 安装启动。

## 平台功能速查

游戏创建 `VitaHost` 时通过 `VitaHostOptions` 选择需要的功能。下表中的 `host` 是应用线程上的宿主实例，`app` 是 `host.Application`。

| 功能 | 启用方式 | 使用位置 |
| --- | --- | --- |
| 系统确认键 | 自动 | 内置菜单与提示图标跟随系统，游戏输入保持 × 为 A、○ 为 B。自绘菜单读取 `host.CircleConfirms` |
| 电池 | 按需查询 | `host.GetBatteryState()` 查询主机，`host.GetControllerBattery(slot)` 查询外接手柄 |
| 体感 | `EnableGravity`、`EnableMotion` 独立启用 | `app.Input.Gravity` 提供滤波重力，`host.Motion` 提供加速度、角速度和可空姿态 |
| 触摸力度 | `EnableTouchForce`，背板还需 `EnableRearTouch` | `host.GetTouchForce(id, rear)` 仅报告当前接触的力度 |
| 软键盘 | `EnableInlineKeyboard` | 支持光标和预编辑。密码框继续用系统弹窗 |
| 异常报告 | 自动 | `await app.Interaction.ShowExceptionAsync(title, error)` 同时保留完整日志 |
| 本地提醒 | `EnableNotifications` | 先检查 `app.Notifications.Delivery`。只能在进程存活期间调度 |
| LiveArea | 注册 `LiveAreaActivated` | 启动和恢复时读取，应用负责校验参数 |
| 前台防休眠 | 临时设置 `host.KeepAwake` | 长任务结束后恢复原值 |
| 系统存档 | 显式调用 `host.SaveSlots` | 传统 `app.Storage.UserData` 和 Registry 保持原路径 |
| 前后摄像头 | 显式调用 `host.OpenCamera` | 复用 I420 缓冲区，退出采集时 Dispose |

[平台验证记录](#平台验证记录)列出复现命令、模拟器结果和待实机确认的行为。

## 从早期 Vita 包升级

- 平台、图形和四个测试项目均在 `WindEngine.slnx` 中。还原整个解决方案需要安装 Vita workload，未安装时可单独构建其他平台的项目。
- VitaHost 默认创建 GXM。Graphics 和 BeforePresent 公开 IGraphicsDriver。需要 GXM 特定操作时，在回调里检查具体类型。自定义驱动通过 VitaGraphicsDrivers 注册。
- 音频默认没有测试计数。需要观察 PCM 的程序可订阅 VitaHostOptions.AudioSubmitted。回调运行于音频线程，数据只在本次调用中有效。
- 使用共享 net10.0 资源项目时将原先的 `WindEngineVitaEffects=true` 改成 `WindEngineEffectTarget=gxm`，仅从 Vita 项目传入。直接使用 net11.0-vita 的应用可省略该属性。WindPack 的 `bundle` 命令保留 `--effect-target gxm` 选项。

从 dev.99 起，NuGet 引用和 `using` 均使用 `WindEngine.Platforms.Vita.Homebrew`。以下带平台版本后缀的测试记录保留了当时的项目名和路径。新构建请使用仓库版本和文首的示例。

## 源码工作区

```powershell
. D:/repos/NativeAOT_vita/ports/vita/activate.ps1
$env:NUGET_PACKAGES = "$HOME/.nuget/packages"
$env:DisableTransitiveFrameworkReferenceDownloads = 'true'
New-Item -ItemType Directory -Force artifacts/packages | Out-Null
dotnet build src/platforms/WindEngine.Platforms.Vita.Homebrew -c Release
```

初始项目引用与两份内嵌 GXP 在 2026-12-17 01:01 验证通过，两个包当时尚无 C# 源码，出现 CS2008。着色器来源和许可见 [Shaders](../../src/graphics/WindEngine.Graphics.Gxm/Shaders/README.md)。

01:02 使用 dotnet build src/graphics/WindEngine.Graphics.Gxm -c Release --no-restore 构建纹理、渲染目标、内核内存与 USSE 映射代码，零错误。设备调用待图形冒烟程序验证。

01:04 GXM 项目构建通过。内置顶点布局为 XY、UV 和预乘 RGBA。批次共享顶点环，切换目标或覆盖已提交内存前结束场景并等待完成。首版用主线程无回调翻页，尚待客体像素读回。

## GXM 像素回读

在专用便携 Vita3K 的 portable/config.yml 设置 `disable-surface-sync: false` 和 `async-pipeline-compilation: false`，使用 Vulkan 和 1 倍分辨率。首轮默认设置下，首帧读回全零，程序按预期失败。请勿用测试脚本覆盖个人配置。执行 `dotnet run --project tests/VitaGxm -c Release -p:VitaVerify=exit "-p:Vita3KPath=路径/Vita3K.exe"`。

01:06:59，WIND00001 的实际 GPU 路径完成离屏清除、矩形覆盖、50% 透明混合、贴图回屏与翻页，整帧校验 bfc1e65d。5 个像素分别为 ff0d0702、ff38220c、ff4115cd、ff26436a 和 ff38220c。托管退出 0。未测真机。

## 平台输入

01:09 平台项目构建通过。前触控进入主输入队列，后触控单独公开。手持机用端口 0，外接 DS3 和 DS4 才报告震动。支持双摇杆径向死区与可选重力采样。需实机核对传感器轴向、外接端口与震动。

## 音频

01:09 平台编译通过。沿用核心 BufferedPcmBus、混音器和限幅器，使用独立工作线程双缓冲提交 48 kHz 立体声。麦克风仅由应用请求时打开 Voice 端口，16 kHz 单声道。未启动录音测试。

## 应用宿主和资源

01:14，WindEngine、WindEngine.Build、WindEngine.Graphics.Gxm 和 WindEngine.Platforms.Vita 已分别用 `dotnet pack <项目> -c Release -o artifacts/packages` 打包。平台包把 WindEngineCollectAssetFiles 的输出交给 VitaAsset，保留 wind-assets/ 相对路径。宿主提供 AppLoop、生命周期、独立存档双快照、设置、缓存、内容下载客户端、文件导入导出、系统语言和链接打开。网络仍受 SDK 的回环和证书限制。Flipside 的包引用构建已正确枚举 5 个资源。首次原生链接因 ZstdSharp 生成的回调引用 RhGetCurrentThunkContext 失败，交由 Vita 运行时解决。

## 应用图标

平台选择 `<WindEngineAppIconPlatform>vita</WindEngineAppIconPlatform>`。复用 WindPack 的图层合成和缩放流程，再切分 RGBA 调色板、写入带透明度的 128×128 索引 PNG，交给 VitaIcon。Flipside 以背景和前景图层生成 14,621 字节的 app_icon.png。在仅安装 11.0.1 runtime 的私有 CLI 中运行 net10.0 构建工具，需要设置 `"-p:WindEngineDotNet=$env:ProgramFiles/dotnet/dotnet.exe"` 选用具有对应 runtime 的宿主。

### 大图集与原生内存

`dotnet pack src/graphics/WindEngine.Graphics.Gxm -c Release`。线性纹理达到 256 KiB 时先分配 CDRAM，失败后回退到 4 KiB 对齐的主存，显示面仍固定使用 CDRAM。Flipside 在默认堆仅用主存时遭遇 0x80024302，原生堆减至 16 MiB 时常驻字体分配失败。调整为 64 MiB 并启用两种存储后，Vita3K 在 0x80024309 后成功回退，双人赛回放已通过 tick 500。最终赛果记录在游戏仓库。

### 系统输入与显示

`dotnet build src/platforms/WindEngine.Platforms.Vita -c Release` 成功。SceImeDialog 提交完整 UTF-16 文本，支持密码、多行、取消和长度限制，剪贴板仅进程内共享。系统对话框由 GXM 独立深度缓冲与显示同步对象呈现。焦点更换时忽略过期输入。可通过 VitaHostOptions.BeforePresent 在交换缓冲之前读取像素。交互式 IME、暂停和恢复仍需实机验证。

### GXM 帧边界

需要 NativeAOT_vita 的 GxmDisplayQueue。原先绕过 GXM 直接提交显示的实现会让 Vita3K 在约 1500 到 1750 比赛帧后退出，切换 surface sync 仍复现。Vita3K e37c806 的 SceGxm.cpp 在 sceGxmDisplayQueueAddEntry 中发送 NewFrame，Vulkan 在这个边界回收资源。切换至 GXM 队列后通过 `dotnet run --project tests/VitaGxm -c Release -p:VitaVerify=exit -p:Vita3KPath=$exe`，离屏、混合和屏幕读回 5 个像素正确。

### WindFX 的 GXM 目标

参照 tests/VitaShaders/Sprite.windfx.json。每个程序是一个预编译的 GXP，Backend 设为 gxm、Format 设为 gxp、CodeKind 设为 Binary、Compiler 设为 copy。两阶段可使用 `{entry}` 占位符，实际读入的二进制均参与源哈希。工具会检查 magic、声明尺寸、填充和阶段位。没有附带专有的 Cg 编译器，也不把 Slang 的其他格式当作 GXP。示例复用上述 SDL 纹理程序及许可。

`dotnet run --project tests/VitaShaders -c Release` 通过，写出 1376 字节的 Sprite.windfx，反向交换阶段会触发 InvalidDataException。

### 执行 WindFX

`dotnet run --project tests/VitaShaders -c Release` 和上述 VitaGxm 命令再次通过。带 tex 名称的资源为 1440 字节。在真实 SceGxm 调用中，WindFX pass 把 FillRect 的默认白像素替换为指定纹理，读回 ff38220c。退出 pass 后再绘制得到 ffffffff，共 7 个像素断言并且 managed-exit 0。

GXM API 版本为 1。外部 GXP 使用 Shaders 下示例的 aPosition、aTexcoord、aColor 和保留的 wvp，片元纹理 0 缺省取本批次源图。额外纹理与默认缓冲的 F32 标量、向量和矩阵按名称查找。已验证自定义常量，额外采样器待验证。暂不支持计算着色器或 MRT。Slang 的自动编译见下文。

### 外接输入

`VitaHostOptions.EnableExternalHid = true` 按秒探测首个键盘和鼠标，处理 HID 键位、US 布局字符、组合键、五键鼠标、双向滚轮和窗口内软件光标。拔出或失焦时释放状态。DS3/DS4 的大小马达分开设置，内置控制器仅报告两个摇杆。此选项默认关闭，内置按键和正面触摸无需开启。

`dotnet build src/platforms/WindEngine.Platforms.Vita -c Release` 和版本 0.1.0-dev.95.vita.5 的四个包均通过。已核对 nupkg 的 lib/net11.0-vita1.0、SDL 授权和平台资源 targets，Flipside 的 project.assets.json 指向同一版本。键盘、鼠标、重力、震动、麦克风、背触以及系统 IME 仍需实机和相应外设验证。

### 宿主、存档和后台任务

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 后使用同一便携配置的 `& $exe --frontend sdl -l 1 -r WIND00002` 再次运行已安装包。首次直接项目引用漏导入平台 targets，游戏打开 app0:/wind-assets/engine.catalog 时失败。补齐后，2026-12-17 01:46 首次记录 visit=1，重启后 visit=2，语言 en-US。两次都重新打开 save.bin 并检查注册表与独立计数文件，Task.Run 写入再读取缓存，呈现 12 帧后返回 0。探针允许 HID、重力和背触，不代表模拟器接入了设备。

## 本地 NuGet 工作流

```powershell
./build/pack-local.ps1 -Platforms Vita
```

已通过，Vita 单平台生成 WindEngine、WindEngine.Build、WindEngine.Graphics.Gxm 和 WindEngine.Platforms.Vita 四个包。安装了 Vita workload 时全平台默认打包列表也包含这两个新包。使用本地包源时同时引用 WindEngine.Build（PrivateAssets=all）和 WindEngine.Platforms.Vita 即可自动收集游戏资源。仅使用 GXM 画图可只引 WindEngine.Graphics.Gxm。0.1.0-dev.95.vita.7 起，WindPack 也能在仅有 .NET 11 的私有 CLI 上运行。

## Hello 和游戏复验

`dotnet publish samples/Hello/platforms/Hello.Vita.Homebrew -c Release` 使用共用 Hello.Client。WIND00003 的交互 VPK 在 Vita3K 全新安装后读取引擎目录并创建 Vulkan 着色器，12 秒后进程仍正常，已安装 eboot SHA-256 与发布目录上游的链接结果一致。此次观察到模拟器提示某帧场景数超过预分配，Vita3K 会追加命令缓冲；实机需继续核对首次字形上传的场景数。

最终 Flipside 在 Vita3K 完成 2660 帧固定输入、胜负与得分校验、返回标题、非静音音频和 960×544 后缓冲检查。交互包单独安装运行。详见 [Flipside 验证说明](https://github.com/YingFengTingYu/FlipsideReloaded/tree/codex/vita/platforms/Flipside.Vita)。旧版只验证了 GXM 精灵绘制。游戏专用 RaceSpriteEffects.slang 的移植和独立效果校验记录在下文。

### 在 WindFX 中从 Slang 生成 GXP

在 .windfx.json 的 Targets 添加 `{"Backend":"gxm","Format":"gxp","Compiler":"slang-gxp","CodeKind":"Binary"}`，两个阶段共用 Source。Windows x64 的 WindPack 使用随包的 Slang 输出 SPIR-V，然后由独立的 [WindEngine.Shaders.Compiler GXM 后端](../../tools/WindEngine.Shaders.Compiler/Backends/Gxm) 生成 USSE 指令、寄存器表、参数表和 GXP。已有的 copy 目标仍可用。无需单独安装 Vita 着色器编译器。格式和编码参考 [open-shacccg](https://github.com/frangarcj/open-shacccg/tree/26da8ebc44717147d002c60d4a80cd6604aace7f) 和 [Vita3K](https://github.com/Vita3K/Vita3K/tree/e37c806c4b9bbeab1de64a45f6bb462a5ba2d766/vita3k/shader)。

当前支持精灵顶点和片元程序。按示例依次提供 float2 位置、float2 UV、float4 颜色。顶点输出位置、UV 和颜色，片元输出单一 float4。支持 F32 标量和向量、float4x4、常见数学函数、比较、动态分支、循环和二维采样。`Int` 常量、类型转换和小整数计数使用 F32 运算，不提供完整的整数精度或溢出语义。三角函数通过范围归约和多项式求值，大角度会损失精度。默认纹理在槽 0，`wvp` 保留给引擎。不支持计算、任意顶点布局、非零显式 LOD 或寄存器溢出。遇到不支持的指令会终止编译。

[GXM 次程序](../../tools/WindEngine.Shaders.Compiler/Backends/Gxm/SecondaryProgram.cs) 可以先计算只依赖常量和 uniform 的不可变结果。编译器先为 uniform、采样器状态和字面量预留空间，再按活跃区间分配次程序的结果。主程序仍要读取的值会一直保留到次程序结束。若 128 个标量位置放不下额外结果，计算留在主程序。纹理采样、依赖顶点或像素输入的计算、分支跳转和循环变量更新始终在主程序。生成 GXP 后会检查 1.5 格式的两个指令区间，预编译输入允许 4 字节对齐。

[USSE 代码生成](../../tools/WindEngine.Shaders.Compiler/Backends/Gxm/Usse.cs) 会优先把需要重排分量的操作数放在 `V32NMAD` 的第一个源位置。对没有分支的顶点程序，若一个主程序算术结果只用于一个输出、分量位置和掩码完全匹配，生成的指令可直接写到输出寄存器。两个输出共享结果时保留临时值。

片元程序采样原始插值 UV 时，`SMP` 可以直接读取主属性寄存器。坐标需要重排或来自 uniform 时先写入临时寄存器。采样器状态仍保存在次属性寄存器。可对照 Vita3K 的 [SMP 字段定义](https://github.com/Vita3K/Vita3K/blob/master/tools/usse-decoder-gen/grammar.yaml#L1192-L1252) 和 [源寄存器解码](https://github.com/Vita3K/Vita3K/blob/master/vita3k/shader/src/usse_decode_helpers.cpp#L83-L95)。

### 着色器回归

[着色器编译器对照](../着色器编译器对照.md) 分别统计 GXM 主程序和次程序的指令数，并说明参考输入的适配方式、Vita3K 回读结果和真机验证状态。

```powershell
dotnet run --project tests/VitaShaders -c Release
dotnet run --project tests/VitaSlang -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"
```

2026-12-17，第一条验证 copy 反向阶段、Slang 重复编译的确定性以及错误后端、非零 LOD、参数宽度的拒绝，生成 Sample.windfx。第二条在 portable Vulkan 1x、同步编译和表面同步下安装 WIND00004。首次只看到蓝色变化，原因是 COLOR0 需要四个浮点分量。改为 float4 后在 08:04:50 读回六点，按测试顺序为 ff0b0703、ff0a5064、ff0e2206、ff0a5064、ff38220c、ff0a1432，覆盖纹理坐标偏移、Gain 参数和带比较的动态循环，managed-exit 0。

`./tests/VitaShaders/test-managed-gxm.ps1 -Vita3KPath $exe` 还会生成 [跨后端测试效果](../../tests/RenderEffectBlend/ManagedShaders.slang)，通过 `VitaShaderProbe` 仅在这次验证中将其装入 WIND00004。脚本验证矩阵、分支、循环变量交换、嵌套循环、取整、三角函数、光照数学、同一帧内更新 uniform、四分量正负数取整、分支内计算 UV 后采样和原有的纹理样例。部分向量读取覆盖 `lerp`、平方根和归一化，4×4 彩色纹理检查 UV 顺序及顶点输出之间的共享。Vita3K Vulkan 下已通过 48 项区域像素检查及单个场景内的 6,144 次 uniform 更新，尚未在实机验证。

[GxmDevice](../../src/graphics/WindEngine.Graphics.Gxm/GxmDevice.cs) 使用 [VitaSDK 的默认 uniform 缓冲区接口](https://github.com/vitasdk/vita-headers/blob/master/include/psp2/gxm.h#L1423-L1427) 为每次绘制绑定独立的顶点和片元参数，避免[环形缓冲区回绕](https://github.com/Vita3K/Vita3K/blob/1cc3d4b1a/vita3k/modules/SceGxm/SceGxm.cpp#L3863-L3896)覆盖尚未执行的绘制。设备按需分配至少 64 KiB 的映射页，每次分配按 16 字节对齐。调用 `sceGxmFinish` 等待 GPU 完成后才能复用这些页。已分配的页保留到设备释放，内存占用随两次同步之间的参数总量峰值增长。

测试在一个目标的不同区域绘制后一次读回。在 Vita3K 中，反复清屏并逐帧读取同一个小离屏目标时，CPU 可能读到上一帧的颜色，而将该目标画到屏幕后的读回正常。请区分这两种读回路径。

### 嵌套循环和提前返回

Flipside 的 Coverage 在第一次完整回放有调用计数，但 FLIP00003 读到绿色 ff00ff00，Vita3K 同时报出 Branch instruction should not be recompiled here。现将循环出口放在回跳之后，条件分支可直接跳出循环，按边保留 phi 复制。GXP 缓存版本升到 2。运行 `dotnet run --project tests/Flipside.Vita.Shaders -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe" "-p:WindEngineVersion=$(([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version)"`，08:13:03 七个像素断言全部通过，覆盖 1/1、1/9、暗区、增白、提亮和边界采样。

### 让 publish 直接编译 Slang

Windows x64 下，引用 WindEngine.Build 的 net11.0-vita 项目会自动为 WindResource 调用 `windpack bundle --effect-target gxm`。使用 [Sample.slang](../../tests/VitaSlang/Sample.slang) 和 [Sample.windfx.json](../../tests/VitaSlang/Sample.windfx.json) 的入参和布局。在资源清单引用 `{"id":"Sample","group":"effects","type":"wind.effect","source":"Sample.windfx.json"}`。已有清单也可以继续写 Sample.windfx，Windows 会优先编译旁边的 .windfx.json。在没有源描述的情况下校验预编译文件的 GXM 阶段。

构建只编译 GXM 目标。描述没有该目标时默认使用 slang-gxp。编译失败会中止构建。共享资源类库如果目标是普通 net10.0，需要从 Vita 项目传入 `WindEngineEffectTarget=gxm`，见 Flipside。主目录之外的依赖使用 WindResourceInput 声明，以便增量构建跟踪。普通多平台离线编译仍用 `windpack effect Sample.windfx.json Sample.windfx` 并显式列出所需 Targets。

`./tests/VitaShaders/test-bundle.ps1` 在只装有 .NET 11 的 CLI 通过。测试创建无预编译文件和 Targets 的项目，首次检测到 GXP，修改 Slang 循环上限后包哈希从 2A79FECB 变为 76E8D450，下一次无改动构建保持不变。源目录没有生成文件。

### 源码和缓存的优先级

`dotnet run --project tests/VitaShaders -c Release` 通过。覆盖 Windows 优先读取同名 .windfx.json、编译出错拒绝旧 .windfx，以及没有描述时允许已经带 GXP 的 .windfx。2026-12-17 08:21:51 使用第二版 GXP 重新运行 WIND00004，六个像素通过。

### 分屏时的顶点缓冲区复用

旧驱动每次结束离屏场景都将顶点游标归零。Vita3K 两次回放在第 750 帧的上窗格看到下窗格的墙，单独读回每一步又会消失。当时同帧换目标时继续向前分配，缓冲不足才在 Finish 后回绕。尝试把 scenesPerFrame 提高到 32 会在 sceGxmCreateRenderTarget 返回 0x805b0003，已恢复为 8。此修复自 .9 起生效，跳过 .8 实验包。

2026-12-17 08:27:33，`dotnet run --project tests/VitaGxm -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 共 11 个像素断言通过。新增同帧复用、透明清屏和局部清除。08:31:13 在 Flipside 重测，未在渲染中插入额外读回，顶窗格 (614,98)、(650,98)、(700,98) 的原始 ABGR 分别为 ff3c1b19、ff44141f、ff3c1b19。

## 统一解决方案

`WindEngine.slnx` 在 Graphics、Platforms、Tests 下分别列出 GXM、Vita 宿主和四个测试项目。项目无条件列入，缺少 Vita workload 时可能会遇到 NETSDK1139。只开发 Vita 时，可以直接构建测试项目，它们通过项目引用构建相关的引擎包，无需为其他平台安装额外工作负载。

```powershell
dotnet sln WindEngine.slnx list
foreach ($name in 'VitaGxm', 'VitaHost', 'VitaShaders', 'VitaSlang') {
    dotnet build "tests/$name" -c Release -m:1
    if ($LASTEXITCODE) { throw "Build failed for $name" }
}
```

2026-12-17 使用 .NET SDK 11.0.101 检查项目清单。主解决方案保留原有 46 个项目及其分组，新增上述 6 个项目。通过临时 .slnf 仅选择这 6 项，执行 `dotnet build artifacts/vita/sln-probe/VitaCheck.slnf -c Release -m:1`，0 警告、0 错误。筛选器只用于本次验证，不随仓库分发。未在同一环境构建其余平台。

### 图形驱动的选择

VitaHost 通过 VitaGraphicsDrivers 创建后端，Graphics 和 BeforePresent 对外使用 IGraphicsDriver。默认工厂注册 GXM，应用仍只需要引用平台包。自定义工厂为宿主提供绘制、系统对话框提交和可选的清理操作。Auto 选第一个注册项，未知后端和工厂错误直接上报。`dotnet build tests/VitaHost -c Release` 通过，测试注入自定义工厂并检查创建、提交、拒绝未注册项与销毁。

### 可选音频观察

平台层的 VitaAudio 只在应用订阅 AudioSubmitted 时同步提供交错立体声 PCM16 只读块，没有默认的逐块非静音扫描或退出时验证输出。2026-12-17 08:51:42，`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 在 Vita3K 安装 WIND00002。自定义工厂、拒绝未知后端、存储、线程池缓存读写和一次性销毁断言均通过，退出 0。日志没有音频统计。

### WindFX 原生编译目标

将 GXM 和 Deko3D 的描述、编译、反射与二进制校验放入各自的 NativeTarget。WindPack 的 bundle 支持 `--effect-target gxm` 或 `--effect-target deko3d`。省略参数仍按资源描述生成所有变体。Windows 上执行 `dotnet run --project tests/VitaShaders -c Release` 验证 GXP 复制、错阶段、生成确定性、DKSH 两个计算 pass 和反射、未知目标和不支持的计算阶段。全部通过。

兼容性对照用系统 .NET 10 运行时，分别对 .9 包和 `dotnet build tools/WindEngine.Pack -c Release` 的 WindEngine.Pack.dll 执行 `dotnet <dll> effect <描述.windfx.json> <输出.windfx>`，再用 Get-FileHash 对比。Deko3d 的 Batch 和 Mesh、RenderEffectBlend 的 Compute 和 TwoTargets、Contours、SpineTwoColor、Flipside RaceSpriteEffects、VitaSlang Sample、VitaShaders Sprite 共九项的完整文件 SHA-256 均一致。

### 构建参数隔离

`WindEngineEffectTarget` 由 Vita TFM 自动设置为 gxm。只有该目标的 WindPack 调用带 `exec --roll-forward Major`，使私有 .NET 11 SDK 可以执行 net10.0 工具。手动离线调用可用系统 .NET 10 或 `dotnet exec --roll-forward Major <WindEngine.Pack.dll> effect <输入> <输出>`。WindEngine.Pack.csproj 恢复至 main 的运行时策略。

`tests/VitaShaders/test-bundle.ps1` 的 MSBuild 参数断言已分别在普通 CLI 和 Vita 私有 CLI 下通过。net10.0、net11.0、Windows、Android 和 Switch 的两项附加参数均为空，net11.0-vita 和带平台版本的 TFM 使用 GXM。此检查只求值构建参数，不需要对应的设备或 workload。

### USSE 编码回归

把物理寄存器编码与虚拟寄存器分配分开，固定指令模板、谓词、操作数修饰和 GLSL 扩展操作均有名称。Vita3K 的 WIND00004、FLIP00003 shaderlog 提供指令字对照。覆盖向量 swizzle、写掩码、比较、条件选择、四分量点积、倒数、采样、颜色转换、未对齐及越界寄存器、向前和向后跳转、20 位有符号位移边界。采样后的指令保留模拟器反汇编中的 NOP，未推断实机同步行为。

普通 SDK 上 `dotnet run --project tests/WindEngine.Tests -c Release` 从基线 380 项增至 382 项，.NET 10.0.16 全部通过。`dotnet run --project tests/VitaShaders -c Release` 的复制与 Slang 生成测试通过。

### GXP 表结构

按 SceGxmProgram 布局命名文件头、相对指针和参数类别。生成端与校验端共用长度和阶段字段的位置。独立测试从文件偏移直接读取 Sample 的四个着色器，验证阶段、指令对齐、第一条 PHAS、参数表边界和尾部填充。运行 `dotnet run --project tests/VitaShaders -c Release` 通过。再次对照 .9 的九组 WindFX 输出，SHA-256 均相同。普通 SDK 执行 `dotnet build src/platforms/WindEngine.Platforms.Windows -c Release -m:1` 和对应的 WindEngine.Platforms.Linux 命令均通过。

## .10 开发包验收

在系统 .NET 11.0.101 SDK 上执行 `dotnet run --project tests/WindEngine.Tests -c Release` 再次通过 382 项。`dotnet build samples/UiGallery/src/UiGallery.Client -c Release -m:1` 生成普通 net10.0 的 4 个资源清单（共 13 份资源）。当时的 WindEngine.Pack.csproj 与 main 基线 f4b46ab5 相同。

在 Windows x64 上激活 Vita SDK，按下列命令复验。$exe 指向独立 portable Vita3K 的可执行文件，测试需要开启 surface sync。生成测试使用上一节的 tests/VitaShaders 命令先生成 Sample.windfx。

```powershell
$v = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
dotnet build tests/VitaHost -c Release -m:1
./build/pack-local.ps1 -Platforms Vita -Version $v
./tests/VitaShaders/test-bundle.ps1 -Version $v
dotnet run --project tests/VitaSlang -c Release -p:VitaVerify=exit "-p:Version=$v" "-p:Vita3KPath=$exe"
```

当时的 Vita 项目和四个本地包生成通过。Graphics.Gxm 包只依赖 WindEngine，Platforms.Vita 包默认依赖 Graphics.Gxm 和 WindEngine。没有 Targets 和现成 .windfx 文件时可以直接编译 Slang。修改源码会更新 bundle，不改源码再次构建则哈希相同。Vita3K 上 WIND00004 的 6 个像素读回正确，managed-exit 0。构建保留已有 NVorbis CA2265 和 VitaSDK 链接器枚举宽度警告。

### Flipside 消费端回归

在相邻的 [Flipside 工作树](https://github.com/YingFengTingYu/FlipsideReloaded/tree/codex/vita) 激活同一 SDK 后执行 `./scripts/test-vita.ps1 -WindEngineVersion $v -Vita3KPath $exe`。2026-12-17 10:01，Vita3K 的 FLIP00003 七个像素检查通过。FLIP00002 完成双人赛 2660 tick，6130 个窗格与 6130 次 Present 一致，合成备用路径 0 次，非静音音频检查通过。winner=0、score=1331、checksum=239D3D68，返回标题后退出 0。普通 `dotnet publish platforms/Flipside.Vita -c Release` 也选择了四个 .10 包，两个 VPK 内的 5 个 wind-assets 文件逐一相同。

仍需实机验证。Vita3K 记录过一次 CDRAM 分配错误 0x80024309，GxmMemory 改用主存。Vulkan 也提示单帧场景数超出预分配。该次回归没有出现画面串扰。Flipside 有既有的 TypeDescriptor IL2026 裁剪警告。以上回归没有覆盖其余平台的设备运行。

## CDRAM 纹理预算

2026-12-17 用临时诊断包记录每次大纹理申请前的 sceKernelGetFreeMemorySize 以及申请结果。Flipside 的 2048×2048 ABGR 图集每张 16 MiB。两块显示面后可用 92 MiB，第 6 张只剩 12 MiB。完整回放观察到 6 次失败，模拟器合并同类日志后只显示一次。根据 [VitaSDK 的错误码](https://github.com/vitasdk/vita-headers/blob/master/include/psp2/kernel/error.h) 和 [可用内存查询](https://github.com/vitasdk/vita-headers/blob/master/include/psp2/kernel/sysmem.h)，0x80024309 表示 CDRAM 没有可用物理页。

显示缓冲仍专用 CDRAM。大纹理按 256 KiB 对齐后检查实时可用量，放不下时直接使用按 4 KiB 对齐的非缓存主存。每次申请重新查询。页碎片或并发申请仍可能使分配失败，只有页耗尽才切换内存类型。查询本身不可用时仍尝试实际分配。不能将模拟器的总预算当成实机常量，主存中的大图集在实机上还需要测量带宽和帧时间。

激活 Vita SDK，在引擎仓库执行 `dotnet run --project tests/VitaGxm -c Release -p:GxmMemoryStress=true -p:VitaVerify=exit "-p:Vita3KPath=$exe"`。显式开启的压力测试持有六张图集，需预留 96 MiB。WIND00001 的前五张令 CDRAM 从 92 MiB 降至 12 MiB，第六张前后均为 12582912 字节。全部释放后恢复至起始值，像素检查通过，退出 0，日志没有 0x80024309。

## 场景配额与读回

Flipside 的诊断运行在标题第一帧记录到 9 次屏幕场景（含 WriteDeviceImage 导致的结束），双人赛期间两个离屏目标最高分别是 20、18 次。统计的是每次 Present 之间每个目标的 sceGxmBeginScene 调用。[VitaSDK 的目标参数](https://github.com/vitasdk/vita-headers/blob/master/include/psp2/gxm.h) 将 scenesPerFrame 定义为预计的场景数。Vita3K 0.2.1 4661 的 [GXM 校验](https://github.com/Vita3K/Vita3K/blob/1cc3d4b1a/vita3k/modules/SceGxm/SceGxm.cpp) 限制为 1 到 8，[Vulkan 后端](https://github.com/Vita3K/Vita3K/blob/1cc3d4b1a/vita3k/renderer/src/vulkan/context.cpp) 会按需再申请命令缓冲并警告。不能由此判定实机会崩溃或也会自动扩容。

每 8 次提交用一个 SceGxmRenderTarget，按需创建，保持同一颜色缓冲、同步对象和绘制顺序。换帧后复用，在纹理释放时销毁。20 次绘制仍需 20 个场景，额外成本是目标的驱动内存，不额外复制颜色面。此处记录的是 .11，当时仍在每个场景结束时执行 sceGxmFinish。

压力测试发现独立问题。复用已经显示过的屏幕时，在旧驱动和分组驱动上，即使只画一次离屏图，Vita3K Vulkan 直接读显示内存也可能漏掉最后一笔。显式等待片段通知和延时均未解决，同包 OpenGL 检查通过。ReadBackBuffer 改用 GXM 点采样、替换写入独立的线性离屏面，保留 GPU 结果。只在明确读回时创建并复用 960×544 缓冲，普通 Present 不做复制。

再次运行上面的 WIND00001 命令，Vulkan 1x、double-buffer、disable-surface-sync=false。连续 9 帧按 24、24、1、7、8、9、16、17、24 次交替绘制，校验累计结果、每笔单独采样、最后一个颜色标记及跨帧复用，通过且无 CDRAM 和场景数诊断。

## .11 本地打包

NVorbis 的 StreamDecoder.Read(Span<float>, ...) 将与 null 的比较改为显式比较 Span<float>.Empty，保留默认 Span 的原有异常路径。系统 SDK 下 `dotnet run --project tests/WindEngine.Tests -c Release` 在 .NET 10.0.16 通过 382 项，CA2265 消失。仍有测试项目编入的 Switch 输入字段 CS0649 提示，未改动该平台。激活 Vita SDK 后 `./build/pack-local.ps1 -Platforms Vita` 成功，生成四个本地包，打包日志没有编译或链接警告。

## Flipside 消费端复测

2026-12-17 以 NativeAOT_vita 071eebf00ef 激活 SDK，在 FlipsideReloaded 的 codex/vita 工作树执行 `./scripts/test-vita.ps1 -WindEngineVersion 0.1.0-dev.95.vita.11 -Vita3KPath $exe`。FLIP00003 的七个像素检查通过。FLIP00002 完成 2660 帧并返回标题，score=1331、checksum=239D3D68，分屏绘制 6952 次、Present 效果 6952 次、fallback=0，音频包含非静音数据，退出 0。独立 `dotnet publish platforms/Flipside.Vita -c Release` 安装 FLIP00001，25 秒时 host ready、进程存活、eboot.bin 一致。三次运行日志均没有前述两条 GXM 警告。额外句柄的驱动内存、主存图集的带宽和帧时间仍待实机测量。

### GXM 提交与动态上传回归

在安装系统 workload 后运行 `dotnet run --project tests/VitaGxm -c Release -p:GxmMemoryStress=true -p:VitaVerify=exit "-p:Vita3KPath=$exe"`。Vita3K Vulkan 双缓冲下，WIND00001 验证 6 张 2048² 纹理、9 帧 1–24 次离屏复用、局部 byte/565 更新、11000 个方块的首尾像素和 WindFX，通过并返回 0。

同一上下文只切换绘制目标时结束场景。CPU 访问、释放和呈现仍等待完成。24 轮交替绘制加读回原本要 50 次 Finish，当前这条路径只在读回时等待一次。复现过同一帧在 65535 个顶点处结束场景并回绕导致早期像素变白，现以 24576 个顶点为一页，按帧内峰值保留，呈现后复用。每次提交最多 6144 个索引，初始顶点和索引逻辑容量从 2228190 降至 798720 字节。动态写入直接按目标行距转换，避免分配整块临时 RGBA 数组。尚无实机时序或帧率数据。

### 原生纹理上传

GXM 实现 `IAssetTextureDriver`。原始数据在返回前复制完成，可立即归还解码缓冲。支持的打包格式为 rgba8888、bgra8888、rgba4444、argb4444、bgra4444、rgb565、bgr565、rgba5551、argb1555。块格式为 BC1–5、ETC1、PVRTC1 的 2/4 bpp RGB 和 RGBA、PVRTC2 的 2/4 bpp。可写的 ushort 图像入口增加 LA88（低字节亮度），仍按可修改 RGBA 图像处理。

单层线性上传按 8 像素对齐，直接复制整段或逐行填零行尾。多层及 PVRTC 使用原生 swizzled 纹理。多层须为 2 的幂，任一边到 1 为止。PVRTC 每层至少 2×2 块。输入沿用引擎紧密 pitch，允许非对齐偏移和倒序存储。不能直传的布局交给引擎选择转换、解码或单层。没有为 BC6H/7、ETC2/EAC、ASTC 声称原生支持。

复用上节 WIND00001 命令，Vulkan、`disable-surface-sync: false` 下 26 项采样、部分读回与错误输入断言通过（退出 0）。8×8 线性 RGBA 缩至 2×2 曾在 Vita3K 报 staging buffer 不足，改用 swizzled 后 RGBA、BC1 均命中指定第三级，PVRTC2 两个非对角块也通过。交叉检查 OpenGL 时，同一 VPK 的 565 两项均将红色显示为蓝色。Vulkan 正常，VitaSDK 的 R5G6B5 别名指向 U5U6U5_RGB，保留该映射。关闭表面同步时连首个读回都为零，不能用于像素验证。仍待实机对照。

### 输入与系统对话框

内置手柄及 DS3、DS4 报告 PlayStation 类型。文本框已激活时按 Start 可重新打开系统输入法。结束输入法或失焦后停止振动，清除挂起的字符与编辑重复，按控制器等待中立状态，两块触摸板分别等触点离开。外接键盘沿用 Switch 的 500 ms 长按门槛和 50 ms 重复间隔。文字与导航、删除分开派发，重新评估修饰键，暂停后不会集中补发。

用系统 SDK 执行 `dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"`。Vita3K 的 WIND00002 退出 0。程序内注入固定报告检查内外置按键、模拟扳机、按住/丢样/松开、字符大小写、Ctrl、退格重复与清空。宿主完成第 2 次存档校验、后台文件和渲染生命周期检查。此测试未实际按下实体手柄或连接键鼠，Start 重开 IME、焦点切换、振动和双触控仍待人工实机验证。

### 固定场景计时

测试项目不指定版本时仍引用工作树的驱动。指定 `GxmBenchmarkVersion` 后只编译 SceneTiming.cs 和相应版本的 NuGet 包。在单独的测试包源中准备两个版本，设置 `$before` 和 `$after` 为各自的版本号，在 PowerShell 中执行

```powershell
foreach ($v in $before, $after, $after, $before) {
    dotnet run --project tests/VitaGxm -c Release "-p:GxmBenchmarkVersion=$v" -p:VitaVerify=exit "-p:Vita3KPath=$exe"
    Select-String -Path (Join-Path (Split-Path $exe) 'portable/vita3k.log') -Pattern 'GXM timing'
}
```

2026-12-17 在 Intel Arc 140V、Vita3K Vulkan 双缓冲上，先用相同版本参数 `dotnet publish`，将两份 VPK 分开保存，按 .11、.12、.12、.11 依次重装并检查 eboot 哈希。每次预热 16 帧，测 80 帧，逐帧验证 24 轮交替绘制的两组像素。计时从 BeginFrame 前开始，到 EndFrame 返回为提交阶段，另计至 ReadBackBuffer 返回的累计耗时。两项均不包含随后调用的 Present。

| 包 | 提交中位数 ms | 含读回中位数 ms | 含读回 P90 ms |
|---|---:|---:|---:|
| .11 | 7.300 | 17.123 | 23.675 |
| .12 | 0.968 | 15.768 | 31.194 |
| .12 | 1.286 | 19.323 | 27.909 |
| .11 | 9.660 | 22.614 | 35.997 |

可确认 CPU 提交阶段阻塞缩短。等待移至读回，读回总时间和尾部耗时波动明显。首次只测读回的一组中两版的中位数也都在 15–16 ms。不能据此推断游戏帧率提升或实机耗时。

### .12 集成验证

2026-12-17 使用 67025e72 的四个 .12 包、系统 dotnet 和 NativeAOT_vita d1f87bd5922。先按文首打包，在相邻 Flipside 工作树执行

```powershell
$v = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
dotnet publish platforms/Flipside.Vita -c Release "-p:WindEngineVersion=$v"
./scripts/test-vita.ps1 -WindEngineVersion $v -Vita3KPath $exe
./scripts/test-vita-package.ps1 -Vita3KPath $exe
```

在 Vita3K Vulkan 下，7 项着色器像素检查、2660 tick 双人赛、非静音音频和返回标题通过，得分 1331、校验值 239D3D68 与 .11 一致。6668 个窗格各调用一次 Present，合成回退 0。交互包 5 项资源 SHA-256 与回放一致，安装的 eboot 相同，启动 25 秒正常。用已发布的旧 SDK 回放发现托管返回后后台线程仍可访问已释放的 newlib 堆，改用修复版后进程正常退出。Vita3K 的系统事件未实现，实机挂起和恢复仍需验证。

### 纹理驻留统计（.13）

在渲染线程调用 `GxmGraphicsDriver.GetAssetTextureMemory()` 统计通过 IAssetTextureDriver 上传且尚未释放的纹理，可传入 `"pvrtc2-4"` 等上传编码筛选。StorageBytes 包含行距和 mip 占用，CdramBytes 和 MainBytes 是按页对齐后的实际分配量。以最终分配的内存类型为准，包括 CDRAM 不足后重试分配到主存的情况。不会把显示面、离屏目标、可写图像、驱动缓冲或 CPU 资源缓存计入资产纹理。查询只遍历当前活跃图像，不在渲染循环中自动采样。

用 `./build/pack-local.ps1 -Platforms Vita` 打包。在系统 dotnet 中设置 VitaPortRoot 指向 d1f87bd5922 的 ports/vita，复跑本文 WIND00001 压力命令。验证两张 PVRTCII 4bpp 小图占 64 字节，主存实际分配 8192 字节，释放后统计归零。26 项采样、场景复用、CPU 写入及顶点分页通过，进程正常退出。Vita3K 的客体内存统计无法反映宿主 Vulkan 解压缓存大小。

### 合并前的兼容性检查

2026-12-17 从 `f4b46ab5` 对比到 `aa40d371`。运行 `dotnet run --project tests/WindEngine.Tests -c Release`，.NET 10.0.16 上 382 个场景通过。共享测试包含输入适配和构建工具，不能代替各平台设备验证。对统一解决方案中的 Vita 平台包单独执行下列诊断，不改系统安装。

```powershell
$project = 'src/platforms/WindEngine.Platforms.Vita.Homebrew/WindEngine.Platforms.Vita.Homebrew.csproj'
dotnet msbuild $project -nologo -t:_CheckForUnsupportedTargetPlatformIdentifier
dotnet msbuild $project -nologo -t:_CheckForUnsupportedTargetPlatformIdentifier -p:MSBuildEnableWorkloadResolver=false
```

安装 Vita 工作负载并正常解析时退出 0，禁用工作负载解析时返回 NETSDK1139。后者模拟无法识别目标平台的情况，未做无 Vita 工作负载的整套 IDE 加载测试。当前按统一解决方案的约定保留无条件包含，使用者需安装工作负载或按需构建项目。推荐使用上文的 11.0.1-dev.2。

默认只有 GraphicsBackend.Gxm。支持 960×544 全屏横向显示、2D 精灵与三角形、单颜色离屏目标、可选的 4× MSAA 和 WindFX 的 GXP 顶点与片元程序。Vita3K 中选择 Vulkan 只改变模拟器的宿主渲染。默认系统输入法提交最终文本，可选用内联键盘。剪贴板限应用内。实机系统事件、音频采集、传感器与外设仍需设备测试。

### GXM 离屏 4× MSAA

使用 `using var scene = context.CreateSceneRenderTarget(width, height, enableMsaa: true);`。检查 `scene.ActualSampleCount` 确认这次分配的采样数。缩小渲染分辨率时也可设置 `context.FrameMultisampling = true`。直接绘制到 960×544 屏幕仍是单采样。多采样目标支持 GPU 绘制，用作纹理或调用 `GetImageData` 时读取已解析的颜色。不能锁定或用 `SetImageData` 写入。

驱动把 [SCE_GXM_MULTISAMPLE_4X](https://docs.vitasdk.org/group__SceGxmUser.html) 传给渲染目标和片元程序。视口保持逻辑尺寸，颜色面保留每个像素的 2×2 样本，场景结束后用一次无混合的 GPU 线性采样取四个预乘颜色的平均值。深度面使用 DF32，按 32×32 瓦片对齐。2D 绘制仍关闭深度写入。

`Capabilities.Targets.Msaa4x` 报告 `Limited`。样本纹理任一边不能超过 4096，逻辑宽或高超过 2048、图形预算不足或 GXM 无法分配多采样资源时，RenderContext 会尝试普通目标，此时请求数为 4，实际数为 1。预算预估按首选内存的页大小计算。`Memory.RenderTargetBytes` 统计颜色、解析和深度缓冲的实际映射字节，包括行尾和页对齐，不含 GXM 句柄的内部开销。

显式读取已读过又重绘的目标时，Vita3K 可能返回第一次的快照。驱动和 `ReadBackBuffer` 共用一块按需分配的 960×544 临时面，交替使用 960、968 像素行距以刷新[模拟器的表面缓存](https://github.com/Vita3K/Vita3K/blob/e2d52ccf8/vita3k/renderer/src/vulkan/surface_cache.cpp#L563-L576)。更大的区域分块读取。普通 GPU 采样和 Present 不会分配这块临时面。

## 平台验证记录

### GXM 多采样和回读

2026-12-19 在 Windows 上用 11.0.1-dev.3 独立版 SDK 和 [Vita3K](https://github.com/Vita3K/Vita3K/releases/tag/continuous) 4696-e2d52ccf8 验证。Windows 包 SHA-256 为 `00444b6ea2a9b69d9df8782ba2bf0c389b4c84ef0309c8d8ca7f2c06654f09ad`。独立 portable 配置使用 Vulkan、1× 分辨率、`memory-mapping: double-buffer`、`disable-surface-sync: false` 和 `async-pipeline-compilation: false`。在 WindEngine 根目录运行，`$port` 指向已准备好的 NativeAOT_vita 的 `ports/vita`，`$exe` 指向专用 Vita3K.exe。

```powershell
. "$port/activate.ps1"
$env:NUGET_PACKAGES = "$HOME/.nuget/packages"
$env:DisableTransitiveFrameworkReferenceDownloads = 'true'
$out = Join-Path $env:TEMP 'WindEngine-VitaGxm'
dotnet run --project tests/VitaGxm -c Release "-p:ArtifactsPath=$out" `
    -p:GxmMemoryStress=true -p:VitaVerify=exit "-p:Vita3KPath=$exe"
```

WIND00001 安装核对 eboot 后退出 0，同包另启动三次均通过。另在新终端使用系统 11.0.1-dev.2 工作负载和独立输出目录执行同一条 `dotnet run`，退出 0，像素与内存结果一致。黑底白三角形在 1× 时只含黑白两色，4× 全图检查还读到三档部分覆盖。下表的映射字节只计对应的 4× 目标。

| 逻辑尺寸 | 映射字节 | ¼ 覆盖 | ½ 覆盖 | ¾ 覆盖 |
| --- | ---: | ---: | ---: | ---: |
| 67×43 | 163840 | 20 | 62 | 20 |
| 257×131 | 1662976 | 63 | 252 | 65 |
| 480×272 | 4833280 | 136 | 484 | 136 |
| 963×549 | 20152320 | 272 | 960 | 272 |

测试还检查同帧立即采样与 CPU 读回逐像素一致、跨帧重绘、子图、预乘透明色、WindFX、反馈和 CPU 写入拒绝、尺寸和预算回退，以及释放后图形统计与可用 CDRAM 恢复。模拟器按[整 MiB 报告 CDRAM](https://github.com/Vita3K/Vita3K/blob/e2d52ccf8/vita3k/modules/SceSysmem/SceSysmem.cpp#L285-L288)。

同版本模拟器上直接使用 GXM 自动降采样的对照包在 67×43 的 1×、4× 均读到 0 个灰阶像素。Vita3K 的 Vulkan [光栅化采样数固定为 1](https://github.com/Vita3K/Vita3K/blob/e2d52ccf8/vita3k/renderer/src/vulkan/pipeline_cache.cpp#L994-L996)，对保留样本的 GXM 目标通过[扩大渲染区域](https://github.com/Vita3K/Vita3K/blob/e2d52ccf8/vita3k/renderer/src/vulkan/context.cpp#L158-L162)和[调整视口](https://github.com/Vita3K/Vita3K/blob/e2d52ccf8/vita3k/renderer/src/state_set.cpp#L151-L162)近似模拟四个采样点。实机的样本布局、图像质量、内存占用和耗时仍待验证。

[系统工作负载 dev.3 的 NuGet 回归](../../tests/VitaGxm/evidence/system-dev.3.txt)也在同版 Vita3K 通过。WIND00001 与 WIND00002 都核对了已安装的可执行文件，托管入口与应用均正常退出。四组多采样像素和映射字节与上表一致。宿主另测输入、系统存档槽、后台缓存与对话框。

要复测已打包的版本，在新终端将 `$exe` 指向专用的 Vita3K.exe，将 `$version` 改为本地包源中的同一版本。省略版本属性可以验证项目引用。

```powershell
$version = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
dotnet run --project tests/VitaGxm -c Release "-p:WindGxmPackageVersion=$version" `
    -p:GxmMemoryStress=true -p:VitaVerify=exit "-p:Vita3KPath=$exe"
dotnet run --project tests/VitaHost -c Release "-p:WindPlatformPackageVersion=$version" `
    -p:VitaVerify=exit "-p:Vita3KPath=$exe"
```

### Vita 系统确认键和手柄信息

使用 11.0.1-dev.2，$exe 指向独立 portable Vita3K。执行 `dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"`，WIND00002 校验通过、退出 0。宿主启动与恢复时读取系统确认键。仅 UI 路由采用这一设置，原始手柄状态和键盘映射不变。自绘菜单可读取 `VitaHost.CircleConfirms`。内置手柄及 DS3、DS4 的名称与按键掩码通过 GetGamepadCapabilities 提供。`GetControllerBattery(slot)` 按需查询外接设备，返回 0–5 档、充电中、已充满或 null。注入测试覆盖两种确认键、双键同按、能力与电量解码，未连接实体手柄。

### 体感和触摸力度

`EnableGravity` 使用引擎低通滤波，失焦时重置。单独打开 `EnableMotion` 可从 `VitaHost.Motion` 读取加速度、角速度和可空的设备姿态。开启 `EnableTouchForce` 后用 `GetTouchForce(id, rear)` 查询当前触点，背板还需要 `EnableRearTouch`。缺失读数返回 null。

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 在 Vita3K 退出 0，覆盖力度边界、四元数校验、采样开关和存档重开。力度、方向和噪声仍需实机标定。Vita3K 4661 报告 AppUtil 初始化与关闭、AppMgr 系统事件和 HID 枚举未实现，不能据此确认挂起恢复或外设行为。

### 电源、运行中通知和 LiveArea

`VitaHost.GetBatteryState()` 按需读取电量、充电和外接电源。前台长任务可暂时设置 `host.KeepAwake = true`，结束后恢复 false。前台每 10 秒重置一次空闲计时，失焦后停止。使用 `EnableNotifications` 才加载通知模块并启用 `Application.Notifications` 的 WhileRunning 调度。仅支持进程存活时的本地提醒。用 `VitaHostOptions.LiveAreaActivated` 接收启动和恢复的 LiveArea 文本，只有注册回调才读取事件，游戏应校验外部输入。

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 退出 0，模拟器报告电量 78%、接入电源。验证了前台 power tick 调用、UTF-16 截断、定时提醒注册和撤销。未发送系统通知，需在设备检查实际显示和休眠行为。Vita3K 的 sceAppUtilReceiveAppEvent 未实现，尚未收到真实 LiveArea 参数。

### 错误弹窗

`Application.Interaction.ShowExceptionAsync` 保留控制台和 last-error.txt 完整报告，把简短 UTF-8 消息交给帧间的 SceMsgDialog。调用方应异步等待，不能阻塞宿主线程。初始化失败仍保留报告，退出时取消未处理的请求。

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 在 Vita3K 启动了真实消息框，测试提交三帧后自动调用 sceMsgDialogAbort，检查任务完成、重新绘制、中文报告回读并退出 0。还需设备手动确认和失焦验证。

### 按需采集摄像头画面

通过 `using var camera = host.OpenCamera(VitaCameraFacing.Back)`（或 Front）显式开始采集，主线程调用 `TryRead`，复用长度为 `VitaCamera.FrameBytes` 的数组。320×240、30 fps、I420，每帧 115200 字节，依次为 Y、U、V。采集时占用 2 MiB 连续主存，失焦关闭，重新进入需要主动打开。无纹理上传和后台采集。

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 在 Vita3K 退出 0，校验平面边界和非法设备拒绝。测试没有打开任何实体摄像头，前后摄像头的图像、帧号及失焦释放需实机验证。

### AppUtil 系统存档槽

`host.SaveSlots.Write(1, bytes, "标题", "副标题", "说明")` 显式写入当前标题的独立存档，`GetInfo(1)` 获取元数据，`Read(1, buffer)` 读入已有缓冲区。空槽返回 null 或 0，写入要求非空数据。占用该槽的 userParam 记录有效字节数，文件名为 `savedata0:/wind1.bin`。不会迁移或修改原有 GameStorage、Registry 和 save.bin。当前没有系统选槽对话框。

连续运行两次 `dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"`，WIND00002 第一次读取空槽，第二次恢复 3 字节，中文元数据和覆盖校验通过。最小复现为先写 8 字节再写 3 字节。普通 FILE 模式保留文件尾部，改用 [FILE_TRUNCATE 模式 1](https://github.com/Vita3K/Vita3K/blob/1cc3d4b1a/vita3k/emuenv/include/emuenv/app_util.h#L144) 后，portable/fs/ux0/user/00/savedata/WIND00002/wind1.bin 实际为 3 字节（707376）。VitaSDK 当前头文件未命名模式 1，实机需确认该模式、挂载和配额，失败会报告原始错误码。

### 内联输入法

设置 `VitaHostOptions.EnableInlineKeyboard` 后，普通文本框使用 SceIme，支持输入类型、回车标签、键盘高度、光标和预编辑。编辑期间暂停向游戏分发按键和触控。密码框、已有选区或打开失败时使用原有 SceImeDialog。引擎拒绝编辑或外部改写文本时关闭内联会话，避免旧输入覆盖新状态。可按 Start 重开。

`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 在 Vita3K 退出 0。实际调用 sceImeOpen、sceImeSetCaret、sceImeUpdate、sceImeClose，收到了 307 像素的键盘高度，随后消息框能初始化、运行三帧并结束。模拟器报告 sceCommonDialogUpdate 未实现，未目视确认弹窗像素。中文预编辑拆分、代理对光标和密码字段排除使用合成输入。完整多语言输入、实机候选与软键盘遮挡还需手动验证。

### 确认图标和输入隔离回归

系统确认键同时影响内置 UI 导航与提示图标。映射仅在当前应用的 UI 服务内生效，保留默认键位、键盘、游戏手柄快照和回放数据。自绘提示可以查询 `host.CircleConfirms`。通用 IInputSource 和 InputDispatcher 与移植前相同。

执行 `dotnet run --project tests/WindEngine.Tests -c Release`，.NET 10.0.16 通过 383 项。新增用例同时检查确认和返回图标、菜单操作、双键和组合键、键盘、Controller 和 GamepadsPolled。`dotnet run --project tests/VitaHost -c Release -p:VitaVerify=exit "-p:Vita3KPath=$exe"` 生成最终包时模拟器正被 FLIP00002 占用，等其退出后直接用 `& $exe --frontend sdl -z -l 1 tests/VitaHost/obj/Release/net11.0-vita/vita/verify/VitaHost.vpk` 重跑，核对安装的 eboot.bin 哈希及同一轮进出标记，WIND00002 退出 0，系统槽恢复 3 字节。

### Flipside 完整回放

WindEngine 在本地 main 构建。使用 11.0.1-dev.2 独立安装和 Vita3K 4661（1cc3d4b1a）。先在 WindEngine 根目录执行以下命令，`$exe` 是专用 portable Vita3K 可执行文件，`$flipside` 指向 [Flipside 的 Vita 检出目录](https://github.com/YingFengTingYu/FlipsideReloaded/tree/0f7bbc6)。按顺序使用同一模拟器配置。

```powershell
$v = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version
$feed = Join-Path $PWD 'artifacts/packages'
./build/pack-local.ps1 -Platforms Vita -Version $v
Push-Location $flipside
try {
    dotnet run --project platforms/Flipside.Vita -c Release `
        "-p:RestoreAdditionalProjectSources=$feed" "-p:WindEngineVersion=$v" `
        -p:FlipsideVitaReplay=true -p:VitaVerify=exit "-p:Vita3KPath=$exe"
} finally {
    Pop-Location
}
```

首次用 `.vita.15` 验证游戏操作，调整菜单图标后用 `.vita.16` 再测。四个本地包与最终 NuGet 缓存的 SHA-256 一致。两轮 FLIP00002 都完成 2660 个逻辑步，winner=0、score=1331、checksum=239D3D68、fallback=0，返回标题并退出 0。游戏回放验证原有流程，选用功能由 WIND00002 单独测试。
