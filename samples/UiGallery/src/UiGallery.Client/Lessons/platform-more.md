## BSD 与 Haiku 桌面

先跑对应宿主的 Hello 示例，再移植 Beacon。确认目标 CPU、运行时、窗口和音频可用后，复用玩法项目。以下入口需要各自的系统库和发布工具，Gallery 只提供接入说明。

- [FreeBSD](../../../../../src/platforms/WindEngine.Platforms.FreeBSD/README.md) 与 [Haiku](../../../../../src/platforms/WindEngine.Platforms.Haiku/README.md) 各有原生桌面入口。
- [NetBSD](../../../../../src/platforms/WindEngine.Platforms.NetBSD/README.md) 和 [OpenBSD](../../../../../src/platforms/WindEngine.Platforms.OpenBSD/README.md) 走经典 Mono。按 [Mono 构建说明](../../../../../docs/classic-mono.md) 核对 .NET Standard 2.1 依赖。

## Tizen TV 与旧版 Windows

[Tizen TV](../../../../../src/platforms/WindEngine.Platforms.Tizen/README.md) 使用 `net8.0-tizen10.0`。让共享项目提供 .NET 8 目标，确认电视遥控器能从默认焦点进入每一组菜单。

[Windows.Legacy](../../../../../src/platforms/WindEngine.Platforms.Windows.Legacy/README.md) 使用 WinForms 和 .NET Framework 3.5。先核对图形驱动与架构，再检查旧运行时的转换依赖。[Windows Phone 7.1](../../../../../src/platforms/WindEngine.Platforms.WP7/README.md) 需要手机 SDK 引用程序集与 XNA Reach 路径。两者都是实验性入口。

## 主机与外部宿主

- [Switch](platform-switch) 使用 libnx，检查底座模式与手柄变化。
- [PlayStation Vita](platform-vita) 使用 GXM，交付 VPK。
- [PS4](../../../../../src/platforms/WindEngine.Platforms.PS4.Homebrew/README.md) 的社区入口使用 `net11.0-openorbis`，GNM 驱动随平台包引入。仓库记录了模拟器运行结果，真机仍需验证。
- Unity 和 Godot 的 Windows x64 Player 宿主由[独立项目](../../../../../README.md#原生平台与第三方宿主)维护。将宿主与 WindEngine 放在同一父目录，按对应项目说明构建。
