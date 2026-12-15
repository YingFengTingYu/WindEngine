## 一批绘制共用什么状态

`SetColor` 与 `GetColor` 设置和读取当前颜色。要让同样的颜色乘到图像采样上，再用 `SetColorizeImages(true)`。`SetFont` 选择本次文字的字体，`GetFont` 可检查当前选择。

<!-- graphics: SetColor / GetColor, SetFont / GetFont, SetColorizeImages / GetColorizeImages -->

把染色滑块从 49% 拖到 51%。同一张图从原色变成偏金色，因为只设置当前颜色通常只改变图元和文字，打开染色后才会把该颜色乘到图像上。要让整张图渐隐，先开启染色，再逐步减小白色的 Alpha。

## 混合模式和纹理过滤

在 `SetDrawMode` 的预览里拉动滑块，滑块五段对应 Normal、Additive、Multiply、Screen 和 SourceAlphaDestinationAlpha。观察两块半透明矩形重合的地方。`GetDrawMode` 返回实际设置。复杂效果调用后，恢复正常混合模式再继续画 HUD。

<!-- graphics: SetDrawMode / GetDrawMode -->

`SetFastStretch` 将快速拉伸选项交给后端。`SetLinearBlend` 会影响支持该选项的贴图提交，例如矩阵贴图或贴图三角形。把纹理放大后对比采样边缘。具体差别取决于后端。这两个开关都有对应的 `Get...`。

<!-- graphics: SetFastStretch / GetFastStretch, SetLinearBlend / GetLinearBlend -->

## 一次绘制结束后还原现场

`PushState` 保存当前 `DrawingContext` 状态并提交设备状态，`PopState` 恢复。`PushColorMult` 把当前有效色推入颜色栈，后续颜色在栈内与它相乘，`PopColorMult` 移除最上层。试试把乘数拉低，栈外的方块仍用自己的颜色。

<!-- graphics: PushState / PopState, PushColorMult / PopColorMult -->

回看最后两组预览。`PushState` 示例中，上方金色块随滑块移动，下方绿色块保持原位。若自己的第二块也移动了，先检查 `PopState` 是否会被提前返回跳过。颜色乘数示例中，左边的白色乘上当前乘数，右边直接使用白色。嵌套淡入淡出时可以用这个办法保留内部元素的相对颜色。

[变换矩阵栈](graphics-transforms) · [裁剪区域](graphics-clipping)
