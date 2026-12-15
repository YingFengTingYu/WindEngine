## 每个顶点需要的位置和 UV

`TriVertex` 的 `X/Y` 是画布坐标，`U/V` 是纹理坐标。测试纹理的左上是 `(0, 0)`，右下是 `(1, 1)`。滑块只移动顶点的位置，UV 保持原值。你会看到图像跟着形状被拉斜。

`DrawTriangleTex` 画一个三角形。`DrawTrianglesTex` 用每三个顶点组成一组三角形，可接收普通数组或 `Span<TriangleVertices>`。批量绘制能共用一张图，也能显式传平移量、颜色、混合模式和裁剪框。

`TriVertex` 和 `TriangleVertices` 都在 `WindEngine.Graphics.Geometry`。先看一个三角形的顶点，再看把两个三角形拼成四边形的写法。

<!-- graphics: DrawTriangleTex, DrawTrianglesTex -->

## 六个顶点为什么只画两片

数组中的 `a, b, c` 是第一片，`a, c, d` 是第二片。它们共享 a 到 c 的对角线。最后一个实参传三角形数 2。若改用 `Span<TriangleVertices>`，每个元素已经包含三个顶点。频繁更新时可以复用数组，每帧只改变化的坐标。

将两个 c 的位置写成不同数值会在对角线留下裂缝。位置相同但 UV 不同则会让图案在接缝处断开。调试时先固定四个角，给它们按顺序填入 (0,0)、(1,0)、(1,1)、(0,1)，再单独调整上边位置。

`DrawTexturedQuad` 直接接收四个角，预览按左上、右上、右下、左下给点。数组或 Span 都有重载。顶点颜色可以单独设，值为 0 时沿用调用颜色。

<!-- graphics: DrawTexturedQuad -->

[绘制纯色图元](graphics-shapes) · [3D 网格](drawing-3d)
