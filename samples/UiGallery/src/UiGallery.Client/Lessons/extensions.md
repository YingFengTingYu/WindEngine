## 自己的项目用到哪项，就加哪组包

用下拉框选择模型、骨骼动画、粒子或视频，查看所需的包以及当前构建能否运行。点「打开对应课程」进入演示。

<!-- preview -->

这些包都需要自己写进项目的 `PackageReference`。版本跟所用的 WindEngine 保持一致。只在构建阶段使用的包可以设 `PrivateAssets="all"`。

| 想做的事 | 手动引用 | 接入位置 |
| --- | --- | --- |
| 构建资源 | `WindEngine.Build` | 在资源项目声明 `WindResource` |
| 编译 Slang / WindFX | `WindEngine.Shaders.Build` | 加到资源构建项目 |
| [导入模型](models) | `WindEngine.Models`、`WindEngine.Models.Build` | 注册 Static / Skinned 加载器 |
| [使用 Spine](spine) | `WindEngine.Animation.Spine`、`WindEngine.Animation.Spine.Build` | [购买适用的 Spine Editor 许可](https://zh.esotericsoftware.com/spine-purchase)后调用 `SpineModule.Register` |
| [使用 Cocos 粒子](particles) | `WindEngine.Particles.Cocos`，导入 plist 时再加 `WindEngine.Particles.Cocos.Build` | 配置发射器或注册资源加载器 |
| [播放 MP4](video) | `WindEngine.Video.Managed` | 安装 `ManagedVideoBackend`，加载 `wind.video` |
| 播放 Tracker 音乐 | `WindEngine.Audio.Tracker` | 创建应用前注册到 `MusicDecoderRegistry` |
| 让玩家写模组 | `WindEngine.Mod`、`WindEngine.Mod.Build` 和所需语言后端 | 定义可导入的游戏能力，再加载 Lua、JS 或托管模组 |
| 更新 C# 玩法 | `WindEngine.Hotfix.ILRuntime` | 标记补丁入口，构建带插桩的首包，再生成匹配补丁 |

## 以模型为例区分构建和运行

把下面的引用放入 `Beacon.Client.csproj` 已有的 `ItemGroup`。起步项目已经引用 `WindEngine.Build`。运行时包提供角色实例和绘制，构建包在编译游戏时把 glTF 变成可加载资源。

```xml
<PackageReference Include="WindEngine.Models" Version="$(WindEngineVersion)" />
<PackageReference Include="WindEngine.Models.Build"
                  Version="$(WindEngineBuildVersion)" PrivateAssets="all" />
```

改完项目文件先重新还原，再构建资源。若构建器不认识 `wind.model`，检查声明 `WindResource` 的项目是否引用了构建插件。若能打包却无法加载，检查是否在第一次 `Load` 前注册了 `StaticModelModule`，并核对挂载的包名和资源 ID。

## 给玩家开放模组，还是给已发布版本打补丁

- 要让多个作者扩展玩法，先运行[金币小游戏](../../../../../samples/Hello/examples/Hello.Mod.Game/README.md)，观察同一计分函数如何分派给不同模组。游戏定义允许调用的 API 和加载顺序。Lua、JavaScript 分别使用 `WindEngine.Mod.Lua` 和 `WindEngine.Mod.JavaScript`，托管 DLL 后端 `WindEngine.Mod.DotNet` 需要 .NET 10。
- 需要更新自己已经发布的 C# 玩法时，先读热更新的首包构建步骤。标记可更新入口，保留首包产物，用配套版本生成补丁。验证时分别启动无补丁版本和带补丁版本，确认只改变预期行为。

[运行时扩展](../../../../../docs/wiki/运行时扩展.md) · [模组、资源包与热更新](mods) · [热更新](../../../../../docs/wiki/热更新.md)
