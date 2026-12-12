## 自己的项目用到哪项，就加哪组包

这些包都需要自己写进项目的 `PackageReference`。版本跟所用的 WindEngine 保持一致。只在构建阶段使用的包可以设 `PrivateAssets="all"`。

| 想做的事 | 手动引用 | 接入位置 |
| --- | --- | --- |
| 构建资源 | `WindEngine.Build` | 在资源项目声明 `WindResource` |
| 编译 Slang / WindFX | `WindEngine.Shaders.Build` | 加到资源构建项目 |
| [导入模型](models) | `WindEngine.Models`、`WindEngine.Models.Build` | 注册 Static / Skinned 加载器 |
| [使用 Spine](spine) | `WindEngine.Animation.Spine`、`WindEngine.Animation.Spine.Build` | [购买适用的 Spine Editor 许可](https://zh.esotericsoftware.com/spine-purchase)后调用 `SpineModule.Register` |
| [使用 Cocos 粒子](particles) | `WindEngine.Particles.Cocos`，导入 plist 时再加 `WindEngine.Particles.Cocos.Build` | 配置发射器或注册资源加载器 |
| [播放 MP4](media) | `WindEngine.Video.Managed` | 安装 `ManagedVideoBackend`，加载 `wind.video` |
| 播放 Tracker 音乐 | `WindEngine.Audio.Tracker` | 创建 应用 前注册到 `MusicDecoderRegistry` |
| 让玩家写模组 | `WindEngine.Mod` | 定义可导入的游戏能力，再加载 Lua、JS 或托管模组 |
| 更新 C# 玩法 | `WindEngine.Hotfix.ILRuntime` | 标记补丁入口，构建带插桩的首包，再生成匹配补丁 |

视频课可以直接播放已打包的 MP4。想试模组或热更新，先跑仓库里对应的 Hello 示例，再把注册和发布步骤移到自己的项目。

[运行时扩展](../../../../../docs/wiki/运行时扩展.md) · [玩家模组](../../../../../docs/wiki/玩家模组.md) · [热更新](../../../../../docs/wiki/热更新.md)
