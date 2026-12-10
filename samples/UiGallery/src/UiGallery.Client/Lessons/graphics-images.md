## 源矩形和目标矩形

源矩形用贴图像素坐标，目标矩形用当前画布坐标。`DrawImage(image, x, y)` 画原尺寸；传入源矩形可以裁出一部分；再指定目标矩形即可独立改变宽、高。`DrawImageF` 用浮点坐标画原尺寸或源区域，移动动画可以保留小数位置。

<!-- graphics: DrawImage · 原始尺寸, DrawImage · 源区域, DrawImage · 目标矩形, DrawImage · 指定宽高, DrawImageF -->

用 `DrawImageMirror` 的 `mirror` 参数在普通与水平翻转之间切换。`DrawImageRotatedF` 的角度是弧度，支持源矩形与自定义旋转中心。把旋转中心放在角色脚下，转身时脚点的位置就容易保持稳定。

<!-- graphics: DrawImageMirror, DrawImageRotatedF -->

## 图集帧和可伸缩边框

示例图集分两行两列。`Image.NumCols` 和 `Image.NumRows` 定义等大的帧，`DrawImageCel` 可以按线性索引或列、行取帧，目标矩形可另行指定。贴图里帧尺寸不一致时，直接传源矩形，或用资源清单里的图集条目。

<!-- graphics: DrawImageCel -->

`DrawImageBox` 把来源按三等分切成九块。四角保留尺寸，边缘与中心补足区域。滑动改变目标宽度时，观察四角和中间的区别。如果素材的边框不是三等分，UI 可用 `UiNineSlicePanelNode.ImageSlice` 单独指定边宽。

<!-- graphics: DrawImageBox -->

示例的 `frame.Texture` 是一张 72 × 72 的测试纹理，`frame.Sprite` 是透明精灵，`frame.Sheet` 和 `frame.Panel` 分别是图集与边框。

[矩阵绘制](graphics-transforms) · [UI 图像与视频](media)
