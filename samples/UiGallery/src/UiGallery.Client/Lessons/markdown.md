## 显示可滚动的帮助页

把 `UiMarkdownNode` 放入 `UiScrollViewNode`，设置 `Markdown`、正文与代码字体。容器宽度变了，文档会重排。长表格适合有一定宽度的阅读区。

<!-- code: UiMarkdownNode, UiScrollViewNode -->

`LinkActivated` 交回链接文本。页内锚点可用 `ScrollToHeading`，切到其他课程由应用处理。图片通过 `ResolveImage` 关联游戏资源；异步读完图片后调用 `RefreshImages()`。

试一下选择和复制文字，再点文档链接。要处理自带剪贴板时，配置 `CopyRequested`。使用触屏时，默认手势滚动；启用 `SelectOnTouchDrag` 后可用同样的手势选字。

<!-- preview -->

[UI 索引](ui-api)
