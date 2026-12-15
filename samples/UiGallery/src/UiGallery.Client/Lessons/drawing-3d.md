## 顶点、索引和矩阵

立方体每面用四个顶点，两个三角形。顶点里有位置、法线、UV 和颜色。预览用了六组深浅不同的顶点颜色，旋转时容易看清每个面。

看 `CreateCube` 里第一组索引。`0, 1, 2` 和 `0, 2, 3` 共用一条对角线，刚好覆盖一个面。下一个面从 4 开始，六个面合计 24 个顶点、36 个索引。着色深浅由顶点颜色提供，所以关闭动态光照也能辨认前后朝向。

先用 `device.CreateMesh(vertices, indices)` 上传几何。在绘制时给每件物体一个世界矩阵，乘上共同的 `view * projection`。每帧先清一次深度，再提交所有不透明网格。预览先画近处的绿色方块，再画远处的橙色方块，交叠处仍然能看到绿色。

<!-- preview -->
<!-- code -->

程序生成网格只用到核心包的 `IStaticMeshDevice`。大量相同物件可以试 `DrawInstances`，按 `MaxInstancesPerDraw` 分批。加载现成模型则用 [Models 模块](models)。

预览先绘制到一张 480 × 270 的离屏目标，再交给 `UiImageNode` 显示。这让例子里的深度和页面其余部分互不影响。

## 遇到拉伸或遮挡错误

- 物体变得又细又长时，检查投影使用的宽高比。这个预览应取 `480f / 270`。用整数相除会得到 1，使用整个窗口比例则会随阅读区宽度产生偏差。
- 背后的不透明方块盖住了前面的方块时，检查两次提交是否使用同一目标，以及中间是否误清了深度。普通半透明表面会做深度测试但不写入深度，可在不透明物体后按从远到近绘制。
- 只有背景时，先用单位世界矩阵和示例相机画一个立方体。确认可见，再逐个恢复缩放、旋转和位移。`System.Numerics` 在此使用行向量，先旋转后平移写作 `rotation * translation`。

## 批量画同一种物件

一排路灯可以复用同一个网格和贴图。为每盏灯准备世界矩阵，再按设备的 `MaxInstancesPerDraw` 分批。下面的 `worlds` 是提前生成的 `Matrix4x4[]`。

```csharp
int batchSize = device.MaxInstancesPerDraw;
for (int start = 0; start < worlds.Length; start += batchSize)
{
    int count = Math.Min(batchSize, worlds.Length - start);
    device.DrawInstances(lampMesh, worlds.AsSpan(start, count),
        view * projection, lampTexture, System.Numerics.Vector4.One);
}
```

`MaxInstancesPerDraw` 为 1 时仍可走同一段循环，此时会逐个提交。用 `DrawMesh` 画单件物体时，矩阵改成 `world * view * projection`。带硬边透明孔洞的贴图可以给 `alphaCutoff` 传阈值。需要每帧改顶点但三角形连接方式固定时，检查设备是否实现了 `IDynamicMeshDevice`，再用 `CreateDynamicMesh` 和 `UpdateMeshVertices`。
