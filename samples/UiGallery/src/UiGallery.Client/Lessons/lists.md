## 决定列表需不需要复用行

`UiScrollViewNode` 提供滚动区域，`UiScrollbarNode.BoundScrollView` 把滚动条绑到区域。内容尺寸和视口尺寸不一样时，可按 `ScrollChanged` 决定是否显示滚动条。

<!-- code: UiScrollViewNode, UiScrollbarNode -->

`UiListNode` 适用于数量不大的列表。几千行时可用 `UiVirtualListNode`，它复用可见范围内的定高行。`SetItems(count, (row, index) => ...)` 中把行颜色、文字、可用状态都按当前索引重设，避免从上一行留下状态。

激活事件接受数据索引。数据源被修改时可调用 `RefreshItems()`。在预览中滚动大列表后，在不同位置点选，确认激活的是当前行。

<!-- preview -->
<!-- code: UiListNode, UiVirtualListNode -->

[树形与表格](data) · [UI 索引](ui-api)
