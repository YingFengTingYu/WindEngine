## 先画背景，再画角色

`OnDraw` 里按顺序画背景、地面、角色和前景。原点在左上，X 向右，Y 向下。用 `SetColor` 搭配 `FillRect`、`DrawLine`，先把场景的坐标标出来。

预览中十字线的交点是旋转轴。拖滑块时，只改精灵的 `Transform2D`，背景不会动。用 `DrawImageTransform` 画整张图，用 `DrawImageMatrix` 传源矩形画图的一部分。图集一般用资源 ID 取子图，可以省下手算 UV 的步骤。

<!-- preview -->
<!-- code -->

画文字时，在初始化阶段用 `Fonts.Create(20)` 创建字体。绘制时设颜色和字体，再调用 `DrawString`。`DrawString` 的 Y 是基线，想紧贴容器时可以用 `UiLabelNode` 布局。

这一课用的透明 PNG 为 200 × 256，场景中画到大约一半尺寸，高像素密度窗口仍有足够的细节。替换素材时先看它在游戏里的最大显示尺寸，再决定文件分辨率。

[资源和图集](resources) · [把整组绘制放进纹理](render-target)
