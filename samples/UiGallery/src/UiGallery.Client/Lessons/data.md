## 目录用 ID，表格用源索引

展开「游戏资源 → 美术」并选中「森林背景」。再到右侧点击两次「大小 KB」，每次都选中第一条记录并查看「交互记录」。这两个预览彼此独立，分别演示树的层级和表格排序。

<!-- preview -->

## 展开后仍能找到同一项

`UiTreeViewNode.SetItems` 接收一组 `UiTreeItem`。每项有 ID、显示文字和可选的子项。ID 在整棵树中要唯一，显示文字可以随语言变化。下面的 `root` 和 `maps` 是程序用的名字。

<!-- code: UiTreeViewNode -->

调用 `tree.SetExpanded("root", true)` 后再 `tree.SelectItem("maps")`。刷新目录时保留相同 ID，树才能关联已有的展开和选中状态。可以把「关卡」改成「地图」再提交同样的树，检查选择。处理 `SelectionChanged` 时也要考虑选中项被移除的情况。

## 表头排序为什么没有改动原数组

`UiDataGridNode.SetItems(columns, count)` 接收列定义和行数。`GetText` 传入源索引，`Weight` 按比例分配宽度。给列指定 `Compare` 后表头才可排序。控件改变的是显示顺序，回调始终可以用源索引读数据。

<!-- code: UiDataGridNode -->

例如大小为 2、10、100 KB，按文本比较会把 10 放在 2 前。显示时用 `i => sizes[i].ToString()`，比较时用 `(a, b) => sizes[a].CompareTo(sizes[b])`。预览的「类别」列只有文字，没有比较函数，可以对照点击。

修改某一行后调用 `RefreshItems()`，当前排序也会重新计算。行数变了再用 `SetItems`，需要保留排序时记录 `SortColumn` 和 `SortDescending`，然后调用 `SortByColumn`。若要编辑单元格，可以在[对话框](overlays)中提交新值。

[列表与滚动](lists) · [UI 索引](ui-api)
