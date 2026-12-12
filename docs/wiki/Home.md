# WindEngine Wiki

第一次接入，从[开发指南](../开发指南.md)的第一个窗口开始。业务项目引用 `WindEngine`，平台入口项目引用对应的 `WindEngine.Platforms.*`。用到 Spine、模型、粒子、MO3 或视频时再加运行时扩展。资源编译器装在构建机上，生成的目录和 bundle 随游戏分发。

## 按包查

| 页面 | 收录范围 |
| --- | --- |
| [WindEngine 主包](核心包.md) | `App`、`Assets`、`Resources`、`Graphics`、`Input`、`UI`、`Localization`、`Accessibility`、`System`、`Audio`、`Music`、`Sound`、`Video` |
| [平台包](平台包.md) | Windows、SDL、Android、iOS、旧 iOS、tvOS、Mac Catalyst、macOS、UWP、Web、OpenHarmony、Switch |
| [图形后端](图形后端.md) | Direct3D 9/11/12、OpenGL / OpenGL ES / WebGL、Vulkan、Metal、WebGPU、Deko3d |
| [运行时扩展](运行时扩展.md) | Spine、Models、Particles.Cocos、Mo3、Video.Managed、Hotfix.ILRuntime |
| [构建与发布包](构建与发布包.md) | WindEngine.Build、插件接口和实现、`windpack`、各目标的 Windows NativeAOT 发布 SDK |
| [测试与示例](测试与示例.md) | WindEngine.Testing、回归程序、浏览器测试及示例项目 |

包名按各项目和[本地打包脚本](../../build/pack-local.ps1)列出。发布 SDK 由[单独的脚本](../../build/pack-windows-aot.ps1)按目标制作。

## 按任务查

- [把素材变成游戏资源](../资源构建.md)，包括清单、图集、构建插件和发布内容。
- [在不同系统发布](../平台包与发布.md)，查 `dotnet publish` 参数、应用入口和工具链。
- [在异步回调里访问 Application](../应用循环.md)，查 `AppLoop`、唤醒和退出规则。
- [管理资源租约](../引擎与资源边界.md)，查资源身份、跨包依赖、挂载和卸载。
- [热更新](热更新.md)，查资源交付、NativeAOT 玩法补丁和联合发布流程。
- [玩家模组](玩家模组.md)，查 Lua、JavaScript、托管 DLL 的共同 Hook、游戏 API 和热重载。
- [代码约定](../代码约定.md)记录仓库的命名和线程规则。

源码入口见 [WindEngine.slnx](../../WindEngine.slnx)。引擎包版本以 [Directory.Build.props](../../Directory.Build.props) 为准。字体、编解码器和平台库的许可证说明见 [licenses](../../licenses/README.md)。
