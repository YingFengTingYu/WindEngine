## 在哪里找到这些类型

| 命名空间 | 常用类型 |
| --- | --- |
| `WindEngine.Graphics.Drawing` | `DrawingContext`、`Color`、`DrawMode`、`Mask` |
| `WindEngine.Graphics.Imaging` | `Image`、`DeviceImage` |
| `WindEngine.Graphics.Geometry` | `TriVertex`、`TriangleVertices` |
| `WindEngine.Graphics.Rendering` | `GraphicsBackend`、`RenderContext`、`IStaticMeshDevice`、`ComputeDevice` |
| `WindEngine` | `Rect`、`FRect`、`Point`、`Transform2D` |
| `WindEngine.Fonts`、`WindEngine.Text` | `Font`、`TrueTypeFont`、`TextTrimming` |

在 `Application.OnDraw` 中直接使用传入的画布。想把某组命令画到另一张纹理时，使用 `Render.BorrowGraphics(target)`。如果代码片段中有 `frame`、`MidX` 或 `Mint`，先看[预览参数说明](drawing-2d)。

## 图元、图像与文字

| 要查的 API | 预览与重载 |
| --- | --- |
| `Clear`、`ClearRect`、`FillRect`、`DrawRect`、`DrawLine`、`PolyFill` | [图元与清除](graphics-shapes)。`ClearRect`、`FillRect` 和 `DrawRect` 都可接收分开的整数参数或 `Rect` |
| `DrawImage`、`DrawImageF`、`DrawImageMirror`、`DrawImageRotatedF`、`DrawImageCel`、`DrawImageBox` | [贴图、图集与九宫格](graphics-images)。分别比较原尺寸、`srcRect`、`destRect`、翻转、旋转中心、线性帧号和行列 |
| `BltMatrix`、`DrawImageMatrix`、`DrawImageTransform`、`DrawImageTransformHelper`、`Translate`、`SetScale`、`PushTransform`、`PopTransform` | [平移、缩放与矩阵](graphics-transforms)。`Translate` 支持整数与浮点参数 |
| `DrawTriangleTex`、`DrawTrianglesTex`、`DrawTexturedQuad` | [贴图三角形与四边形](graphics-mesh-2d)。数组、Span 和显式绘制参数在该课说明 |
| `DrawString`、`DrawStringF`、`DrawStringMatrix`、两种 `DrawText`、`DrawTextFragment` | [文字、排版与测量](graphics-text)。可以传入排好的横排或竖排布局 |
| `WriteString`、`DrawStringColor`、`WriteWordWrapped`、`DrawStringWordWrapped`、`GetWordWrappedHeight` | [文字、排版与测量](graphics-text)。根据重载读出行宽、最后一行宽度或行数，或限制字符数 |
| `SetClipRect`、`ClipRect`、`ClearClipRect` | [裁剪区域](graphics-clipping)。支持矩形或分开的坐标 |
| `PushMask` | [裁剪区域](graphics-clipping)。可嵌套形状、路径、反向和图片遮罩 |

## 颜色和状态

`SetColor/GetColor`、`SetFont/GetFont`、`SetDrawMode/GetDrawMode`、`SetColorizeImages/GetColorizeImages`、`SetFastStretch/GetFastStretch`、`SetLinearBlend/GetLinearBlend`、`PushState/PopState`、`PushColorMult/PopColorMult` 都有可操作的对照。`SetDrawMode` 同时接收枚举和整数。 [颜色、混合与状态](graphics-state)

## 上下文、借用和还原

- `render.BorrowGraphics(target)` 借用一个 `DrawingContext`。在 `using` 作用域内通过 `scope.Graphics` 绘图。`g.Borrow()` 复制当前画布状态和全部目标，作用域结束后恢复之前的绑定。
- `Reset()` 恢复初始绘制状态，保留当前目标。局部改动可用 `PushState()` 和 `PopState()` 配对。
- `Context` 访问设备所属的 `RenderContext`。`Targets` 给出当前画布的有序颜色附件，`DestImage` 是首个附件或屏幕的占位图。
- `GetEffect(definition)` 取得设备上的效果实例。模型、离屏目标和效果步骤见[渲染管线](render-target)。
- `RenderContext.CreateGraphics` 可用于跨帧持有的画布。用完调用 `PrepareForReuse()`，再释放目标。引擎负责管理传给 `OnDraw` 的画布。

## 检查当前画布

若贴图位置不对，依次查看 `TransX`、`TransY`、`ScaleX`、`ScaleY`、`ScaleOrigX`、`ScaleOrigY` 和 `ClippingRectangle`。颜色异常时比较 `Color` 和 `EffectiveColorMult`，再检查 `ColorizeImages`。`Is3DEnabled` 和 `Is3D()` 描述当前目标，特定网格或计算功能还需检查设备接口。

[DrawingContext 源码和全部签名](../../../../../src/WindEngine/Graphics/Drawing/DrawingContext.cs)
