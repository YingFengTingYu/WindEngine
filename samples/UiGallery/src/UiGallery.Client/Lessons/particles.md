## 发射、停下、等粒子消失

下面喷出的粒子用 `ParticleDefinition` 在代码里配置。点「停止发射」后，新粒子不会出生，画面里的粒子会飞完自己的寿命。「重新发射」用同一个随机种子恢复开头的效果。

<!-- preview -->

## 从一条直线调出一束火花

引用 `WindEngine.Particles.Cocos`，导入同名命名空间和 `System.Numerics`。以下配置在进入场景时创建一次，`system` 和 `renderer` 保存到字段。把 `AngleVariance` 先设为 0，再改为 35，比较发射方向。

```csharp
var system = new ParticleSystem(
    new ParticleDefinition
    {
        MaxParticles = 80, Life = 1, Angle = 90, AngleVariance = 35,
        Speed = 100, Gravity = new(0, -136), StartSize = 7, EndSize = 1
    },
    seed: 19);
var renderer = new ParticleRenderer(app.Render);
// OnUpdate
system.Update((float)elapsed.TotalSeconds);
// OnDraw
var transform = Matrix3x2.CreateScale(1, -1) * Matrix3x2.CreateTranslation(240, 190);
renderer.Draw(graphics, system, app.Render.WhiteImage, transform);
```

Cocos 的 Y 向上，引擎的屏幕 Y 向下，所以绘制时先翻转一次，再移动到发射点。

`Life` 和 `Update` 用秒，角度用度。初始发射率是 `MaxParticles / Life`，上例是每秒 80 个。改成 `system.EmissionRate = 20`，稳定后大约同时看见 20 个。若加大发射率却看不到更多，先对照 `Count` 与容量上限。只把速率降到 0 不会将系统标为已停止，等待 `IsFinished` 前要调用 `Stop()`。

## 从素材文件创建发射器

如果美术给的是 Cocos / Particle Designer 的 plist，另外手动引用 `WindEngine.Particles.Cocos.Build` 和 `WindEngine.Build`。清单里声明 `wind.cocos-particle`，在 `properties.texture` 填贴图资源 ID。运行时调用 `CocosParticleModule.Register(app)`，再从加载的 `ParticleAsset` 调用 `CreateSystem(seed)`。粒子还在绘制时保留这份租约。

## 做一簇命中火花

持续喷射可以改 `EmissionRate`。爆发特效可以先 `Stop` 关闭自动发射，再调用 `AddParticle()`。`Reset(seed)` 会清空旧粒子并开始新一轮，随后还要重新关掉自动发射。

```csharp
system.Reset(seed: 25);
system.Stop();
system.PositionType = ParticlePositionType.Free;
system.Position = hitInCocosSpace;
for (int i = 0; i < 16 && system.AddParticle(); i++) { }
```

`Free` 让已发出的粒子留在世界坐标，适合火花。想让特效随角色的位置和变换一起走，可用 `Grouped`。在更新中继续调用 `Update`，等 `IsFinished` 为真再移除发射器。

[plist 清单与混合模式](../../../../../docs/Cocos粒子.md)
