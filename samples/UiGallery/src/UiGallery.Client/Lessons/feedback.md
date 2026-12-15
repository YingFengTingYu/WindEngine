## 从等待连接到加载完成

点「开始加载」，观察上方进度条和下方消息如何变化。预览用时间模拟进度。再点「显示警告」和「显示 Toast」，比较两种提示停留的时间。关闭提示条后再次触发警告，它应该重新出现。

<!-- preview -->

## 什么时候能显示百分比

`UiProgressBarNode.Value` 适合有总量的读档。在知道总量前使用 `IsIndeterminate`。`UiProgressRingNode` 用于小块空间，配置 `Thickness` 与可访问名称后，可在内容区域显示等待状态。

例如首包需要下载 4 MB，已收到 1 MB，默认范围下 `Value` 应为 0.25。计数器为整数时先转成浮点数，避免整数相除一直得到 0。总量还未知时跳过除法。

```csharp
progress.IsIndeterminate = totalBytes <= 0;
if (totalBytes > 0)
    progress.Value = Math.Clamp((float)receivedBytes / totalBytes, 0f, 1f);
```

<!-- code: UiProgressBarNode, UiProgressRingNode -->

## 成功、失败与重试

`UiInfoBarNode` 在页面内显示消息，可以设置文字、类型、操作和关闭按钮。`UiToastLayerNode.Show(...)` 显示一条短暂提示，也可以用 `Clear()` 提前清除。

<!-- code: UiInfoBarNode, UiToastLayerNode -->

将「已保存」这类无需响应的结果交给 Toast。失败时停止更新进度，给 `UiInfoBarNode` 设置原因和重试入口，同时恢复 `Visible = true`。重试时把进度清零，取消上一次加载，避免第一次请求的迟到结果盖掉新状态。

`UiSeparatorNode` 在同一面板分开功能区，可改方向、粗细和颜色。

<!-- code: UiSeparatorNode -->

[异步加载与取消](async) · [UI 索引](ui-api)
