## 选哪个坐标工具

| 想做什么 | API |
| --- | --- |
| 把同一批调用向右或向下挪动 | `Translate` 累加 `TransX` 和 `TransY`，整数、浮点重载都可用 |
| 按固定原点放大普通贴图 | `SetScale` 影响按位置或源区域绘制的 `DrawImage` 路径。显式目标矩形已经指定尺寸 |
| 让多次绘制一起使用一层矩阵 | `PushTransform` 和 `PopTransform`。成对使用，常放在 `try` / `finally` 中 |
| 变换整张图或指定区域 | `DrawImageTransform` 用整图，`DrawImageMatrix` 用源矩形 |
| 同时给位置、源矩形和 blend | `DrawImageTransformHelper` |
| 使用完整矩阵并明确裁剪、颜色和模式 | `BltMatrix`。位置放在矩阵里，坐标不叠加 `DrawingContext.Translate` |

在矩阵示例中把滑块拉到中点。示例用 `frame.Radians` 把 0–1 映射到 −π 至 π，0 弧度时精灵朝上。需要绕场景中的固定点旋转时，依次平移到原点、旋转、移回去。

<!-- graphics: Translate, SetScale, PushTransform / PopTransform, DrawImageMatrix, DrawImageTransform, DrawImageTransformHelper, BltMatrix -->

[贴图重载](graphics-images) · [DrawingContext API 索引](graphics-api)
