## WindEngine 是什么

WindEngine 是用 C# 写的跨平台游戏框架。它提供游戏循环、2D 绘制、3D 网格、UI、输入、音频和资源管理。游戏从一个 `App` 开始。你在代码里写更新和绘制，平台宿主负责打开窗口或取得系统表面，然后把系统输入和生命周期交给 `App`。

把玩法放进 `net10.0` 的共享项目。切换平台时，共享项目可以继续用，只需换入口项目、窗口配置和发布工具。用 [第一个 2D 游戏](start-2d) 里的 `Program.cs` 和 `FirstGame.cs` 对照，前者创建 Windows 宿主，后者写玩法。

## 支持的目标系统

- 桌面可用 Windows 原生窗口，或通过 SDL 面向 Windows、Linux 和 macOS。
- 移动端、电视与设备宿主包括 Android、iOS、旧 iOS、tvOS、Mac Catalyst、macOS 原生、OpenHarmony 和 Switch。仓库也有 UWP 入口。
- 浏览器使用 WebAssembly，Canvas 通过 WebGL 或 WebGPU 呈现。

各项目需要相应的 SDK、工作负载和签名环境。各系统最低版本、图形 API、窗口类型和发布命令见 [平台与发布](platforms)。

## 开发语言

游戏逻辑和调用引擎 API 用 C#。GPU 计算和自定义渲染效果的示例用 Slang；资源清单用 JSON，语言表是 UTF-8 文本。Web 与 OpenHarmony 的平台壳可能用到 JavaScript 或 ArkTS，你仍然可以把玩法写在共享的 C# 项目里。

[配置开发环境](development) · [引擎源码与示例](../../../../../README.md)
