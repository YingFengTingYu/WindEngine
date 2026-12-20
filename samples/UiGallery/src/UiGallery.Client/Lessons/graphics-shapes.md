## 在一个目标上画图

`FillRect` 填充整个矩形，`DrawRect` 沿矩形内侧画一圈 1 像素宽的边框。给填充加边框时，先调用 `FillRect`，再换颜色，用同一个 `Rect` 调用 `DrawRect`。

在 1 倍画布上，`Rect(10, 20, 4, 3)` 占据横向 10 到 13、纵向 20 到 22 的区域。边框的最右列是 13，最下行是 22。空矩形会跳过，宽或高只有 1 像素时，整条线只画一次。

<!-- graphics: FillRect, DrawRect -->

`DrawLine` 接收两个整数端点。`PolyFill` 按数组顺序连接顶点。凸多边形可以传 `convex: true`，凹多边形走扫描转换。传入的 `numVertices` 只计算数组中要使用的部分。在 `PolyFill` 的预览里从左向右拖动，可以把底边推成凹口。

<!-- graphics: DrawLine, PolyFill -->

## 清空和盖一层颜色的区别

半透明的 `FillRect` 会与旧画面混合，完全透明的填充不会抹掉上一帧。要给离屏目标挖一个透明窗口，先画底色再用 `ClearRect`。切换这两种绘制示例，比较只清中间一块和整张目标一起改变。

`ClearRect` 按当前裁剪框清成透明，目标随后叠到背景上就能看到挖空区域。`Clear(color)` 清除整个目标，游戏通常用它开始一帧，离屏渲染中也用它清掉上一轮的颜色。

<!-- graphics: ClearRect, Clear -->

这些图元使用 `DrawingContext` 当前颜色、平移和混合状态。示例在进入绘制前设置好画布、字体和默认颜色。`frame.Amount` 是滑块的 0–1 值，`frame.Centered` 返回居中矩形。

[混合和颜色](graphics-state) · [裁剪区域](graphics-clipping) · [DrawingContext API 索引](graphics-api)
