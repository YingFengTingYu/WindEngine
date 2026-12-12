## 在一个目标上画图

`FillRect` 填充像素区域，`DrawRect` 的右边和下边落在 `x + width` 与 `y + height`，`DrawRectInside` 把描边收进 `FillRect` 对应的像素区域。需要把边框和填充叠在同一区域时，选 `DrawRectInside`。

<!-- graphics: FillRect, DrawRect, DrawRectInside -->

`DrawLine` 接收两个整数端点。`PolyFill` 按数组顺序连接顶点。凸多边形可以传 `convex: true`，凹多边形走扫描转换；传入的 `numVertices` 只计算数组中要使用的部分。在 `PolyFill` 的预览里从左向右拖动，可以把底边推成凹口。

<!-- graphics: DrawLine, PolyFill -->

`ClearRect` 按当前裁剪框清成透明，目标随后叠到背景上就能看到挖空区域。`Clear(color)` 清除整个目标，游戏通常用它开始一帧，离屏渲染中也用它清掉上一轮的颜色。

<!-- graphics: ClearRect, Clear -->

这些图元使用 `DrawingContext` 当前颜色、平移和混合状态。示例在进入绘制前设置好画布、字体和默认颜色。`frame.Amount` 是滑块的 0–1 值，`frame.Centered` 返回居中矩形。

[混合和颜色](graphics-state) · [裁剪区域](graphics-clipping) · [DrawingContext API 索引](graphics-api)
