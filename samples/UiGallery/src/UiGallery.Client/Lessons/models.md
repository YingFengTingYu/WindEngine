## 从 glTF 到游戏里的对象

在共享项目手动引用同版本的 `WindEngine.Models`，并把 `WindEngine.Models.Build` 作为构建依赖引用。构建包可加 `PrivateAssets="all"`。资源工程还需要 `WindEngine.Build`。

在清单里给普通 glTF / GLB 用 `wind.model`，带皮肤和动作的文件用 `wind.skinnedModel`。有底色贴图时，将图片单列为 `wind.image`，再用 `"properties": { "image.0": "BeaconColor" }` 关联模型的第 0 张图。

对照 [Gallery 模型清单](../../../assets/models/models.pack.json) 把 `beacon.gltf` 和 `beacon-rig.gltf` 放在清单旁边。将两条 `resources` 记录并入 Beacon 自己的清单时保留原有包名和类名，重新构建后 `new BeaconResources(Resources)` 会多出 `BeaconModel` 和 `BeaconRig` 两个属性。`WindEngine.Models` 是包名，这里的模型类型导入 `WindEngine` 即可。

## 分开管理模型数据和角色姿势

静态模型调用 `StaticModelModule.Register(app)`，加载后就能用 `Draw(world * viewProjection)`。骨骼模型调用 `SkinnedModelModule.Register(app)`，每个角色从同一份模型创建自己的 `CreateInstance()`。在更新里按秒采样，在绘制里传入世界矩阵和摄像机。退出场景时先释放实例，再释放模型租约。

预览里的两份模型造型一样。切到「骨骼模型」后观察顶部摆动，底座保持原来的姿势。底层可走 GPU 蒙皮或 CPU 更新动态网格。预览中的「骨骼模型」会在设备提供其中一种能力时出现。

<!-- preview -->
<!-- code -->

如果想让两个信标错开半个动作，使用同一份 `model.Value` 创建第二个实例，让第二个实例采样 `seconds + model.Value.GetClipDuration(0) / 2`，再给它一个不同的世界矩阵。两份姿势各自推进，模型资源只加载一次。自备模型先检查 `ClipCount` 大于 0，再使用索引 0。

## 按动作名播放，再衔接到下一个动作

下例的 `rig` 是 `model.Value`，假设自己的模型导出了 walk 和 run 两个动作。用 `GetClipIndex` 找动作，找不到时会返回 −1。做状态切换时，用 `SampleBlended` 对两套姿势插值。传给它的 `walkSeconds` 和 `runSeconds` 是各动作的播放时钟，`blend` 从 0 移到 1。

```csharp
int walk = rig.GetClipIndex("walk");
int run = rig.GetClipIndex("run");
if (walk >= 0 && run >= 0)
    actor.SampleBlended(walk, walkSeconds, run, runSeconds, blend);
```

`GetClipDuration` 可给时间轴设上限。动作只给上身的一些骨骼打了关键帧时，可以用 `SampleLayered` 叠到下半身继续跑的姿势上。用 `GetNodeTransform` 读骨骼的模型空间矩阵，就可以给角色头顶的标记计算位置。

## 点选静态模型

用 `TryPickBounds` 先用包围盒粗筛，想确定三角形命中再用 `TryPick`。从摄像机生成射线后，把它变换到模型空间再传入。用 `GetPrimitiveName(hit.Primitive)` 找到被点到的部件，下一帧可以给它高亮。

[模型清单与纹理映射](../../../../../docs/资源构建.md#静态模型)
