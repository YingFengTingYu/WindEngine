# PS4Host 模拟器验收

本套件在 Windows x64 的 PowerShell 7.3 以上环境使用 [NativeAOT_OpenOrbis 11.0.1-preview.4](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/releases/tag/v11.0.1-preview.4)、[OpenOrbis v0.5.4](https://github.com/OpenOrbis/OpenOrbis-PS4-Toolchain/tree/b458dfd9d2f5c40aa249b127c9b9b4488afdc686) 和 [shadPS4 v.0.21.0 SDL](https://github.com/shadps4-emu/shadPS4/tree/11557f2eb60b3b00712c8887c30852de7615d6df)。SDK 固定 .NET 11.0.101、[runtime 和 ILC 基线](https://github.com/dotnet/runtime/commit/81b3306e17ccc2f3f29c7ffa492fa03a46fca299)及 LLVM 18.1.8。本目录仅用于测平台层。普通游戏只需引用 NuGet 包和运行 `dotnet publish`，见[宿主使用说明](../../src/platforms/WindEngine.Platforms.PS4.Homebrew/README.md)。

## 复现

安装 SDK 并配置模拟器。同步检出对应版本的 NativeAOT_OpenOrbis 源码，供原生探针读取 [shadPS4 补充头](https://github.com/YingFengTingYu/NativeAOT_OpenOrbis/tree/v11.0.1-preview.4/eng/bindings/shadps4)。断开实体手柄，在 WindEngine 根目录运行。

```powershell
$env:DOTNET_PROCESSOR_COUNT = '2'
./tests/PS4Host/test.ps1 -Sdk C:/oo/sdk -Port ../NativeAOT_OpenOrbis -StressSeconds 120
```

默认使用项目引用。要测试本地包，请在引擎仓库根目录运行 `./build/pack-local.ps1 -Platforms PS4`，再给测试命令追加 `-PackageVersion $version`。用 `$version = ([xml](Get-Content ./Directory.Build.props -Raw)).Project.PropertyGroup.Version` 读取统一版本。脚本会核对还原的核心、GNM 和平台包的 SHA-512。重新打包同一版本时，请使用新的 NuGet 缓存目录。

每次运行使用新的输出目录。默认位于 `artifacts/ps4host/<时间戳>`。可传入未存在的 `-Out` 目录，省略 `-StressSeconds` 则跳过长测。先用公开的 C 头及库生成原生对照，再调用一次 `dotnet publish`。所有托管模式从同一份 `PS4Host.pkg` 解包运行。脚本核对 PKG、eboot 哈希、退出码和预期日志标记，最后仅收集 `evidence` 子目录中的精简记录。其余输出包含测试用户目录、ELF、链接图和 PCM，复核后可删除该次测试目录。

键鼠消息只发送给本次启动进程的 SDL 窗口，测试不写全局输入、不读取真实用户存档。鼠标测试通过两次 F7 解除模拟器的相对捕获，确保滚轮消息不被 [SDL 原始输入分支](https://github.com/shadexternals/sdl3/blob/d5af35e3fbb5bb6555ed00e69740d52af2a4e877/src/video/windows/SDL_windowsevents.c#L1517) 丢弃。非静音测试将 SDL 输出重定向到本次进程的磁盘驱动，未修改系统音量。

## 记录与边界

本轮使用独立版 SDK 和本地包，共 19 次模拟器运行，含 10 次原生对照和 9 次托管运行。[preview.3 的历史记录](evidence/preview.3/)另存。

[同一份 PKG 的记录](evidence/preview.4/package.json)、[ELF 和 Jaguar 静态审计](evidence/preview.4/audit.log)、[绑定导入清单](evidence/preview.4/bindings.json)以及各目录中的 `guest.log`、`result.json` 可用于逐项核对。Windows 上此版模拟器在游戏退出后通常返回 `0x80000003`。只有 guest 返回 0、没有超时、没有未预期的严重错误且标记齐全才通过。

| 功能 | 原生对照 | NativeAOT | 结果与范围 |
| --- | --- | --- | --- |
| 主循环及基础手柄 | [pad](evidence/preview.4/pad/) | [host](evidence/preview.4/host/) | 模拟器已跑。手柄重开、双马达命令替换和定时停止、720p、后台缓存与 GC |
| 四手柄与触摸 | [multi](evidence/preview.4/multi/) | [host-multi](evidence/preview.4/host-multi/) | 模拟器已跑。[F5 / F4 虚拟用户](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/sdl_window.cpp#L302-L329) 从一位增至四位，再退回一位。四路独立按键、跨手柄双触点、1080p 到逻辑 720p |
| 键盘和鼠标 | [hid](evidence/preview.4/hid/)、[mouse](evidence/preview.4/mouse/) | [host-hid](evidence/preview.4/host-hid/)、[host-mouse](evidence/preview.4/host-mouse/) | 模拟器已跑。B、N 键同时按下和松开、美式文本、相对移动、同帧点击及滚轮。重复按键及五键映射另用合成报告验证 |
| 手柄文本编辑 | [ime](evidence/preview.4/ime/) | [host-ime](evidence/preview.4/host-ime/) | 模拟器已跑。确认、OPTIONS 重开、取消和中止。托管端另测强制压缩 GC 后读回、文档变化取消和安全字段拒绝 |
| 显示和生命周期 | [system](evidence/preview.4/system/) | [host](evidence/preview.4/host/) | 模拟器已跑。安全区比例 1、事件队列为空。90% 安全区和暂停恢复用合成状态验证。模拟器[固定前台状态](https://github.com/shadps4-emu/shadPS4/blob/11557f2eb60b3b00712c8887c30852de7615d6df/src/core/libraries/system/systemservice.cpp#L1778-L1794)，非空系统事件回调只编译 |
| 音频 | [audio](evidence/preview.4/audio/)、[tone](evidence/preview.4/tone/tone.json) | [host](evidence/preview.4/host/)、[host-tone](evidence/preview.4/host-tone/tone.json) | 模拟器已跑。左右声道分别为 375 Hz、750 Hz 方波。在 48 kHz 双声道浮点输出中逐帧核对振幅与相位。两段各至少 8192 个连续正确帧，中间至少 4096 个连续静音帧。未经人耳试听 |
| 系统存档 | [save](evidence/preview.4/save/)、[restore](evidence/preview.4/restore/) | [host-save](evidence/preview.4/host-save/)、[host-restore](evidence/preview.4/host-restore/) | 模拟器已跑。挂载、覆盖、卸载、UTF-8 设置、后台并发文件及独立缓存。第二个进程仅导入首轮的 `data` 和 `home/<user>/savedata`，对比[七个文件的 SHA-256](evidence/preview.4/host-restore/files.json) |
| 连续运行 | 无独立综合对照 | [host-stress](evidence/preview.4/host-stress/) | 模拟器已跑。120.025 秒内绘制 7197 帧，提交 5,761,536 帧静音音频，替换 120 次纹理，完成 13 次强制 GC 和存档检查。GC 后堆较首帧增加 290,432 字节。[模拟器进程内存](evidence/preview.4/host-stress/emulator-memory.csv) 单独采样 |

以上均为**真机未验证**。模拟器部分服务为简化实现。虚拟输入与马达命令的成功返回无法验证物理手柄的触感、实体 USB 设备、硬件音频路径、实际系统弹窗或断电持久性。测试只提交独立测试数据，未上传游戏包、原始音频或模拟器配置。
