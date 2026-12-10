## 层级和表格

`UiTreeViewNode.SetItems` 接收 `UiTreeItem`。每个节点需要稳定且唯一的 `Id`，这样数据刷新后才能恢复展开和选择。用方向键试试展开、进入子项与折回父级。

<!-- code: UiTreeViewNode -->

`UiDataGridNode.SetItems(columns, count)` 根据源数据绘制只读表格。`UiDataGridColumn.GetText` 提供单元格内容，`Weight` 分配列宽，给列加 `Compare` 后点表头可排序。回调拿到源索引，可以直接在原数据表里找相应记录。

<!-- preview -->
<!-- code: UiDataGridNode -->

修改源数据后调用 `RefreshItems()` 重新显示。要编辑单元格，可另开面板，再把已提交的值写入数据源。

[列表与滚动](lists) · [UI 索引](ui-api)
