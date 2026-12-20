## 使用前先购买许可

在游戏中集成 `WindEngine.Animation.Spine` 需要购买适用的 **Spine Editor 许可**。WindEngine 包里有 Spine Runtime，发布含该运行时的游戏时，要按官方条款随游戏附上运行时许可和版权声明。

[官方购买页（中文）](https://zh.esotericsoftware.com/spine-purchase) · [Spine Editor 许可协议](https://esotericsoftware.com/spine-editor-license) · [Spine Runtime 许可](https://esotericsoftware.com/spine-runtimes-license)

## 先让信标动起来

这一课的信标有身体和天线两根活动骨骼，包含 `idle` 与 `hop` 两段动画。在页首可以反复切换，观察天线怎么从当前姿势混到下一个动作。

Gallery 的发布版默认带 Spine 示例。取得许可后，可以在仓库根目录用下面的命令跑调试版。发布目录中的 `licenses/Spine/LICENSE` 是随运行时分发的许可文本。

```powershell
dotnet run --project samples/UiGallery/platforms/UiGallery.Windows -p:WindGallerySpine=true -- Direct3D11 0 spine
```

<!-- preview -->

## 接到自己的游戏

1. 手动引用 `WindEngine.Animation.Spine`、`WindEngine.Build` 和 `WindEngine.Animation.Spine.Build`。构建包可设 `PrivateAssets="all"`，三个包用同一版。
2. 准备 Spine 4.3 的骨架数据、atlas 文本和 PNG 页。骨架和 atlas 用 `wind.binary`，页用 `wind.image`。在 `wind.spine` 的描述文件里把 atlas 页名映射到页的资源 ID。
3. 引入 `using WindEngine.Animation.Spine;`，初始化时调用 `SpineModule.Register(app)`，挂载自己的 catalog，加载 `SpineAsset`。同一个资产可以创建多个动画实例。
4. 在逻辑更新里传入实际秒数。UI 用 `SpineNode.Update` 和 `SpineNode` 默认绘制，场景绘制也可以交给 `SpineRenderer`。

<!-- code -->

切场景时先移除节点，再释放 renderer 和骨架租约。贴图由骨架的资源依赖保留。对照 [Gallery 的资源清单](../../../assets/spine/spine.pack.json) 和[构建文档](../../../../../docs/资源构建.md#动画构建插件)可以看到文件怎么串起来。

## 沿着依赖排查缺图

先看 [beacon.spine.json](../../../assets/spine/beacon.spine.json)。`skeleton` 指向清单里的 `Skeleton`，`atlas` 指向 `Atlas`。`images` 的左边 `beacon.png` 必须与 atlas 页名一致，右边 `Page` 是图片资源 ID。替换素材时先核对这三处，再检查大小写和导出版本。

只显示初始姿势时，确认更新回调持续调用 `node.Update`。把 `SetAnimation` 放在动作改变的那一刻，若每一步都重设，同一个动作会不断从开头开始。预览里的「待机」和「弹跳」各自循环，下面练习一次性跳跃。

## 播完一次再回到待机

角色初始化时调用 `SetMix`，指定两个动作之间的过渡秒数。按钮触发时用 `SetAnimation` 立即换成跳跃，再用 `AddAnimation` 把待机排到后面。传入的名字必须和导出的动作名一致。

```csharp
// 初始化时为两个方向设过渡。
animation.SetMix("idle", "hop", .12f);
animation.SetMix("hop", "idle", .18f);

// 收到跳跃指令时，只执行一次。
animation.SetAnimation("hop", loop: false);
animation.AddAnimation("idle", loop: true);
```

有备用皮肤的骨架可以调用 `SetSkin("winter")` 换装。要同时叠加瞄准等上身动作时，给它另一个 `trackIndex`，并在制作动画时只给需要覆盖的骨骼打关键帧。
