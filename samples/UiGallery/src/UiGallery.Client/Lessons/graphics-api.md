## 图元、图像与文字

| 要查的 API | 预览与重载 |
| --- | --- |
| `Clear`、`ClearRect`、`FillRect`、`DrawRect`、`DrawRectInside`、`DrawLine`、`PolyFill` | [图元与清除](graphics-shapes)。区域调用可接收分开的整数参数或 `Rect`，其中 `DrawRectInside` 只接收 `Rect` |
| `DrawImage`、`DrawImageF`、`DrawImageMirror`、`DrawImageRotatedF`、`DrawImageCel`、`DrawImageBox` | [贴图、图集与九宫格](graphics-images)。分别比较原尺寸、`srcRect`、`destRect`、翻转、旋转中心、线性帧号和行列 |
| `BltMatrix`、`DrawImageMatrix`、`DrawImageTransform`、`DrawImageTransformHelper`、`Translate`、`SetScale`、`PushTransform`、`PopTransform` | [平移、缩放与矩阵](graphics-transforms)。`Translate` 支持整数与浮点参数 |
| `DrawTriangleTex`、`DrawTrianglesTex`、`DrawTexturedQuad` | [贴图三角形与四边形](graphics-mesh-2d)。数组、Span 和显式绘制参数在该课说明 |
| `DrawString`、`DrawStringF`、`DrawStringMatrix`、两种 `DrawText`、`DrawTextFragment` | [文字、排版与测量](graphics-text)。可以传入排好的横排或竖排布局 |
| `WriteString`、`DrawStringColor`、`WriteWordWrapped`、`DrawStringWordWrapped`、`GetWordWrappedHeight` | [文字、排版与测量](graphics-text)。根据重载读出行宽、最后一行宽度或行数，或限制字符数 |
| `SetClipRect`、`ClipRect`、`ClearClipRect` | [裁剪区域](graphics-clipping)。支持矩形或分开的坐标 |

## 颜色和状态

`SetColor/GetColor`、`SetFont/GetFont`、`SetDrawMode/GetDrawMode`、`SetColorizeImages/GetColorizeImages`、`SetFastStretch/GetFastStretch`、`SetLinearBlend/GetLinearBlend`、`PushState/PopState`、`PushColorMult/PopColorMult` 都有可操作的对照。`SetDrawMode` 同时接收枚举和整数。 [颜色、混合与状态](graphics-state)

## 上下文、借用和还原

- `Graphics.GetNew(context, target)` 从池中取一个上下文；`GetNew(graphics)` 以已有 `Graphics` 的状态为起点。通常通过 `RenderContext.CreateGraphics` 创建离屏用的绘制对象。借用的对象用 `PrepareForReuse` 归还，宿主传给 `OnDraw` 的对象由宿主管理。
- `Reset` 将状态回到初始值。`CopyStateFrom` 复制 `GraphicsState` 的绘制状态。嵌套式临时改动用成对的 `PushState` 和 `PopState`。
- `Is3D()` 读取当前目标的图形能力标记。`GetEffect(definition)` 从设备取得 `RenderEffect` 实例，只查询效果本身，不会产生一次绘制。模型、离屏目标和效果步骤见 [渲染管线](render-target)。
- `GraphicsState` 上有 `Context`、`DestImage`、平移、缩放和原点、`ClippingRectangle`、颜色、字体、混合模式、颜色栈与采样相关字段。一般用对应方法更新。`WriteColoredString` 决定旧式文字是否解析颜色标记。
- `Graphics.RenderDevice` 和 `Graphics.RenderContext` 供渲染代码使用。`StateStack` 是状态栈实现；`PFActiveEdgeList`、`PFPoints`、`PFNumActiveEdges`、`PFNumVertices` 是多边形扫描用的工作数据，绘制业务图元时直接用 `PolyFill`。

[Graphics 源码和全部签名](../../../../../src/WindEngine/Graphics/Graphics.cs)
