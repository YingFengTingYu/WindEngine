## 选哪个坐标工具

| 想做什么 | API |
| --- | --- |
| 把同一批调用向右或向下挪动 | `Translate` 累加 `TransX` 和 `TransY`，整数、浮点重载都可用 |
| 按固定原点放大普通贴图 | `SetScale` 影响按位置或源区域绘制的 `DrawImage` 路径。显式目标矩形已经指定尺寸 |
| 让多次绘制一起使用一层矩阵 | `PushTransform` 和 `PopTransform`。成对使用，常放在 `try` / `finally` 中 |
| 变换整张图或指定区域 | `DrawImageTransform` 用整图，`DrawImageMatrix` 用源矩形 |
| 同时给位置、源矩形和 blend | `DrawImageTransformHelper` |
| 使用完整矩阵并明确裁剪、颜色和模式 | `BltMatrix`。位置放在矩阵里，坐标不叠加 `DrawingContext.Translate` |

## 先看单张图的原点

在 `Translate` 示例中把滑块拉到 50%，贴图从 x = 50 移到 200，画在平移之前的边框留在原位。再看 `SetScale`，原图宽 72，左边放在中心左侧 36 的位置。把缩放原点设在画面正中，宽度变化时图案中心会留在原位。

<!-- graphics: Translate, SetScale -->

## 让两张图绕同一点转

在矩阵示例中把滑块拉到中点。示例用 `frame.Radians` 把 0–1 映射到 −π 至 π，0 弧度时精灵朝上。需要绕场景中的固定点旋转时，依次平移到原点、旋转、移回去。

<!-- graphics: PushTransform / PopTransform -->

中间的小方块在 `PopTransform` 后绘制，作为不随场景旋转的参照。`PushTransform` 和 `PushState` 管理的内容不同。用了哪一组 Push，就在 `finally` 中配对调用相应的 Pop，避免后续界面也跟着旋转。

## 只变换一张图

下面三种调用都会给位置叠加画布的 `Translate`。矩阵版取 72 × 72 纹理的中间 56 × 56，四周各去掉 8。试着先把旋转设为 0，再改源矩形，方便区分裁切和旋转。

<!-- graphics: DrawImageMatrix, DrawImageTransform, DrawImageTransformHelper -->

`BltMatrix` 直接使用给定的矩阵、裁剪框和颜色。示例把 `MidX`、`MidY` 写进矩阵。若从上面的写法切过来后图片跑到左上角，先确认有没有遗漏这一步。

<!-- graphics: BltMatrix -->

[贴图重载](graphics-images) · [DrawingContext API 索引](graphics-api)
