## 拖动的是数据

给源节点的 `DragDrop` 指定 `UiDragDropBehavior`，用 `CreatePayload` 返回物品、列表项或其他数据。目标通过 `CanDrop` 判断能否接收，在 `Dropped` 中修改原列表和目标列表。

<!-- code -->

`UiDropContext` 包含源节点、目标、载荷和可选的指针位置。键盘与手柄也能拾取和放下，这时仍应根据数据改状态。用预览先尝试有效目标，再试无效目标和取消。

<!-- preview -->

允许拖动的来源与目标要能被看见、命中或聚焦。拖动完成后可以把焦点交还给移动后的控件。 [输入路由](input-routing)
