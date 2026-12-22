## 源矩形和目标矩形

在预览顶部选「DrawImage · 源区域」，把滑块拖到一半，纹理右侧会被裁掉。再选「DrawImage · 目标矩形」改变宽度，完整图案会被压窄或拉宽。`DrawImage(image, destRect, srcRect)` 先写画到哪里，再写从图中取哪一部分。

源矩形用图片自身的逻辑坐标，目标矩形用当前画布坐标。`DrawImage(image, x, y)` 画原尺寸。传入源矩形可以裁出一部分。再指定目标矩形即可独立改变宽、高。`DrawImageF` 用浮点坐标画原尺寸或源区域，移动动画可以保留小数位置。

<!-- graphics: DrawImage · 原始尺寸, DrawImage · 源区域, DrawImage · 目标矩形, DrawImage · 指定宽高, DrawImageF -->

## 为什么高清图只显示一半

`Image.Width` 和 `Height` 是逻辑大小，`PixelWidth` 和 `PixelHeight` 是实际像素。比如一张 200 × 256 的独立图片调用 `SetLogicalSize(100, 128)` 后，逻辑大小是 100 × 128。此时取全图用 `new Rect(0, 0, image.Width, image.Height)`。上传和回读纹理仍用实际像素。若只想在一处缩放，直接传目标矩形即可，避免改变其他使用者看到的尺寸。

## 镜像与旋转

用 `DrawImageMirror` 的 `mirror` 参数在普通与水平翻转之间切换。`DrawImageRotatedF` 的角度是弧度，支持源矩形与自定义旋转中心。把旋转中心放在角色脚下，转身时脚点的位置就容易保持稳定。

<!-- graphics: DrawImageMirror, DrawImageRotatedF -->

## 图集帧和可伸缩边框

示例图集分两行两列。`Image.NumCols` 和 `Image.NumRows` 定义等大的帧，`DrawImageCel` 可以按线性索引或列、行取帧，目标矩形可另行指定。贴图里帧尺寸不一致时，直接传源矩形，或用资源清单里的图集条目。

<!-- graphics: DrawImageCel -->

按行从 0 开始数。左上 0、右上 1、左下 2、右下 3。预览的 `frame.Sheet` 是 48 × 48，一个格子宽高都是 24。第 2 帧对应列 0、行 1，左上角是 (0, 24)。格子按整数等分，准备素材时让宽高能整除列数和行数。

`DrawImageBox` 把来源按三等分切成九块。四角保留尺寸，边缘与中心补足区域。滑动改变目标宽度时，观察四角和中间的区别。如果素材的边框不是三等分，UI 可用 `UiNineSlicePanelNode.ImageSlice` 单独指定边宽。

<!-- graphics: DrawImageBox -->

示例的 `frame.Texture` 是一张 72 × 72 的测试纹理，`frame.Sprite` 是透明精灵，`frame.Sheet` 和 `frame.Panel` 分别是图集与边框。

[矩阵绘制](graphics-transforms) · [UI 图像与视频](media)
