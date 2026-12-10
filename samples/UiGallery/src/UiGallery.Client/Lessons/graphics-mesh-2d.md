## 每个顶点需要的位置和 UV

`TriVertex` 的 `X/Y` 是画布坐标，`U/V` 是纹理坐标。测试纹理的左上是 `(0, 0)`，右下是 `(1, 1)`。滑块只移动顶点的位置，UV 保持原值。你会看到图像跟着形状被拉斜。

`DrawTriangleTex` 画一个三角形；`DrawTrianglesTex` 用每三个顶点组成一组三角形，可接收普通数组或 `Span<InlineArray3<TriVertex>>`。批量绘制能共用一张图，也能显式传平移量、颜色、混合模式和裁剪框。

<!-- graphics: DrawTriangleTex, DrawTrianglesTex -->

`DrawTexturedQuad` 直接接收四个角，预览按左上、右上、右下、左下给点。数组或 Span 都有重载。顶点颜色可以单独设，值为 0 时沿用调用颜色。

<!-- graphics: DrawTexturedQuad -->

[曲线与背景用普通图元绘制](graphics-shapes) · [3D 网格](drawing-3d)
