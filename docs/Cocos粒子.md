# Cocos 粒子

`WindEngine.Particles.Cocos` 同时支持 .NET 8 和 .NET 10，运行时只依赖 `WindEngine`。命名空间为 `WindEngine.Particles.Cocos`。构建插件 `WindEngine.Particles.Cocos.Build` 在 .NET 10 上读取 Cocos/Particle Designer XML plist，输出 `wind.cocos-particle` v1 二进制资源，通过显式资源 ID 引用 `wind.image`。

模拟参考 [Cocos2d-x 3.6 ParticleSystem](https://github.com/cocos2d/cocos2d-x/blob/cocos2d-x-3.6/cocos/2d/CCParticleSystem.cpp) 和 [ParticleSystemQuad](https://github.com/cocos2d/cocos2d-x/blob/cocos2d-x-3.6/cocos/2d/CCParticleSystemQuad.cpp)。版权与 MIT 原文见 `licenses/components/Cocos2d-x`，源码版本记录见 `provenance/cocos-particle.json`。

## 验证粒子混合

在 Windows 上运行下面的命令。示例在内存中生成纹理和粒子，在 Direct3D 11 离屏目标上绘制，随后读回像素核对混合结果。输出文件默认为 `artifacts/cocos-particle/blends/d3d11-blends.png`，可用 `--output <目录>` 自定义输出目录。

```powershell
dotnet run --project samples/Hello/examples/Hello.CocosParticle -c Release -- --verify-blends
```

## 构建与资源

```json
{
    "package": "game",
    "namespace": "Game",
    "class": "ParticleResources",
    "resources": [
        {
            "id": "RainTexture",
            "group": "weather",
            "type": "wind.image",
            "source": "rain.png"
        },
        {
            "id": "Rain",
            "group": "weather",
            "type": "wind.cocos-particle",
            "source": "rain.plist",
            "properties": { "texture": "RainTexture" }
        }
    ]
}
```

`texture` 必须是资源 ID；可以引用同包、跨包或者图集子图。构建插件生成正式依赖，加载粒子资源时由 ResourceManager 保留贴图租约。只有配置发生编译，PNG 仍经过引擎原有图片导入流程。plist 若带内嵌 `textureImageData`，先将贴图保存为独立图片，再声明为 `wind.image`。

```powershell
dotnet build tools/WindEngine.Particles.Cocos.Build -c Release -p:NuGetAudit=false
dotnet run --project tools/WindEngine.Pack -c Release -p:NuGetAudit=false -- bundle game.pack.json game.catalog --code ParticleResources.g.cs --plugin tools/WindEngine.Particles.Cocos.Build/bin/Release/net10.0/WindEngine.Particles.Cocos.Build.dll
```

使用 NuGet 和 MSBuild 时，给两个包都设置 `GeneratePathProperty="true"`，再给构建包设置 `PrivateAssets="all" ExcludeAssets="all"`。在 `WindEnginePrepareResources` 之前，从 `$(PkgWindEngine_Particles_Cocos)` 和 `$(PkgWindEngine_Particles_Cocos_Build)` 各自的 `lib/net10.0` 中取出运行时和插件 DLL，复制到同一个中间目录。将该目录下的 `WindEngine.Particles.Cocos.Build.dll` 加入 `WindResourcePlugin`。可运行的示例见 [NuGet 消费测试](../build/verify-packages.ps1)。

插件为粒子条目生成 `WindEngine.Particles.Cocos.ParticleAsset` 类型的资源句柄。游戏运行时只需引用 `WindEngine.Particles.Cocos`，无需加载构建插件或解析 XML。

## 游戏侧调用

在 Application 注册资源模块，然后挂载包含粒子与贴图的资源目录：

```csharp
CocosParticleModule.Register(app);
app.Resources.MountAssetCatalog("game", "game.catalog");
ResourceLease<ParticleAsset> lease =
    app.Resources.Get<ParticleAsset>(new ResourceId("game", "Rain")).Load();
ParticleSystem system = lease.Value.CreateSystem(seed: 1701);
system.Position = new(480, 540);
ParticleRenderer renderer = new(app.Render);

// OnUpdate：时间单位为秒。应用循环负责固定步长和追帧。
system.Update((float)elapsed.TotalSeconds);

// OnDraw：内部保持 Cocos Y-up；最后转换到 WindEngine Y-down。
Matrix3x2 camera = Matrix3x2.CreateScale(1, -1)
    * Matrix3x2.CreateTranslation(0, 540);
renderer.Draw(graphics, system, lease.Value.Texture, camera);

// 停止新增粒子，已有粒子继续运动，直到 IsFinished。
system.Stop();
```

`ParticleAsset` 不拥有贴图；绘制期间保持 `lease` 有效，场景销毁时释放租约。`ParticleSystem` 和 `ParticleRenderer` 只有托管状态，无需 Dispose；两者都由所属 Application 线程更新/绘制。场景根据 `IsFinished` 自行移除发射器。

`Reset(seed)` 会立即清空旧粒子并重新开始；显式传入 seed 可重复播放相同随机序列。不传 seed 则接着使用当前随机序列。系统采用固定容量数组，CPU 更新不按帧分配；渲染器复用三角形数组。

## 参数与跟随

- 支持重力模式的速度、重力、径向/切向加速度、初始方向旋转，以及半径模式的起止半径和角速度；颜色、尺寸、旋转按寿命线性变化。
- 默认发射率严格采用 Cocos 3.6 的 `MaxParticles / Life`；忽略 plist 的 `emissionRate`。例如粒子上限为 700、寿命为 6 秒时，默认每秒发射约 116.67 颗。游戏可以显式设置 `system.EmissionRate`。
- `sourcePosition` 是节点位置，不会再叠加到每颗粒子的局部位置。大小结值 -1、半径结值 -1、无限时长 -1 保留原语义；颜色在出生时夹到 0–1。
- `LocalTransform` 和 `ParentTransform` 共同描述节点/父节点变换。`Position` 是 LocalTransform 的平移部分。FREE 固定出生时的世界发射点；RELATIVE 跟随父节点并补偿发射器位置变化；GROUPED 完整跟随节点。旋转与缩放按 Cocos 3.6 的当前矩阵作用于粒子偏移和四边形。位置类型须在发射前设定，切换前用 Reset 清空。
- 采用显式 32 位随机数状态，x86/x64 都可用。随机数生成器不等同 Cocos 的全局 RNG，因此不承诺与原生 Cocos 逐颗随机结果相同。
- XML 导入接受 `integer` 元素中的小数。重复键采用 Cocos 的最后值覆盖规则。运行时二进制有版本标识和参数验证。

## 绘制约定

PNG 通过标准图片导入流程预乘透明度。粒子使用引擎的贴图三角形绘制，支持裁剪和图集 UV。下表列出 plist 可用的混合因子。

| 源因子 | 目标因子 | 绘制模式 |
| --- | --- | --- |
| `ONE` 或 `SRC_ALPHA` | `ONE_MINUS_SRC_ALPHA` | `Normal` |
| `SRC_ALPHA` | `ONE` | `Additive` |
| `SRC_ALPHA` | `DST_ALPHA` | `SourceAlphaDestinationAlpha` |

导入器读取 XML plist。场景挂接、发射器移除、暂停和销毁由游戏控制。
