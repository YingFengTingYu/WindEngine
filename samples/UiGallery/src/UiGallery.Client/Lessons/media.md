## 静态图像、九宫格和视频

`UiImageNode.Image` 接收资源租约里的 `Image`，`Stretch` 决定填满、等比缩放或裁切。可点击时设 `Clickable` 和 `AccessibleName`，再处理 `Activated`。

<!-- code: UiImageNode -->

`UiNineSlicePanelNode` 保留边角，用 `ImageSlice` 指定四边源图大小，用 `ContentPadding` 为子项留内边距。可以拉伸整个面板来验证边框是否变形。

<!-- code: UiNineSlicePanelNode -->

`UiVideoNode` 显示播放器输出，为它设置 `Player`、`AutoPlay` 等属性。它可代管播放器，卸载节点时按配置释放。想只看播放器操作，可以打开 [装载和播放视频](video)。

<!-- preview -->
<!-- code: UiVideoNode -->

[贴图、图集与九宫格](graphics-images) · [UI 索引](ui-api)
