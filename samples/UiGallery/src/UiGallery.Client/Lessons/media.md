## 先确定谁持有图片

点一下左侧纹理，在交互记录里检查是否出现「图片已激活」。右侧点「加载并播放」，试暂停再回到开头。两边都能在 UI 树中显示，但图片需要持有资源租约，视频还需要管理播放器和解码生命周期。

<!-- preview -->

## 头像和背景图的缩放

`UiImageNode.Image` 接收资源租约里的 `Image`，`Stretch` 决定填满、等比缩放或裁切。可点击时设 `Clickable` 和 `AccessibleName`，再处理 `Activated`。

<!-- code: UiImageNode -->

例如把 200 × 100 的图放进 100 × 100 的框。默认 `Uniform` 等比缩到 100 × 50，剩下的空间留白。`UniformToFill` 保持比例并填满框，会裁掉一部分左右内容。`Fill` 直接拉伸为正方形。若图标需要交互，`Clickable = true` 会同时开启自身命中与焦点。

## 边框和内容分别留多宽

`UiNineSlicePanelNode` 保留边角，用 `ImageSlice` 指定四边源图大小，用 `ContentPadding` 为子项留内边距。可以拉伸整个面板来验证边框是否变形。

<!-- code: UiNineSlicePanelNode -->

若源图有 5 个单位的边线和更宽的阴影，先调整 `ImageSlice`，直到拉宽时圆角不被拉长。然后单独改 `ContentPadding` 让文字离开边框。两项作用的位置不同，改内边距无法修复变形的图案。

## 视频离开页面以后

`UiVideoNode` 显示播放器输出，为它设置 `Player`、`AutoPlay` 等属性。它可代管播放器，卸载节点时按配置释放。想只看播放器操作，可以打开 [装载和播放视频](video)。

<!-- code: UiVideoNode -->

默认 `AutoPlay` 和 `OwnsPlayer` 都为真。上例关闭自动播放并显式调用 `Play()`。如果控制器要跨页保留播放器，在赋给节点前设 `OwnsPlayer = false`，最后由控制器释放。隐藏节点只隐藏显示区域，想停止声音还要显式暂停。

[贴图、图集与九宫格](graphics-images) · [UI 索引](ui-api)
