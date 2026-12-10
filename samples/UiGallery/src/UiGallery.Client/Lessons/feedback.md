## 确定进度和不确定进度

`UiProgressBarNode.Value` 适合有总量的读档。在知道总量前使用 `IsIndeterminate`。`UiProgressRingNode` 用于小块空间，配置 `Thickness` 与可访问名称后，可在内容区域显示等待状态。

<!-- code: UiProgressBarNode, UiProgressRingNode -->

`UiInfoBarNode` 是页面中的告知，文字、类型、动作和关闭按钮都可设。`UiToastLayerNode.Show(...)` 在短时间内出一条提示，可用 `Clear()` 清除。下面可以分别启动加载、显示警告和弹出通知。

<!-- preview -->
<!-- code: UiInfoBarNode, UiToastLayerNode -->

`UiSeparatorNode` 在同一面板分开功能区，可改方向、粗细和颜色。

<!-- code: UiSeparatorNode -->

[UI 索引](ui-api)
