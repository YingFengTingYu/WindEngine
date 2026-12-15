## 搜索结果的第一行是哪一项

在右侧输入 `gold`，只剩下 `icon_gold 图标`。按 Enter 确认，展开「交互记录」。它在原始数组中排第二，因此回调收到索引 1。过滤只改变候选项的显示次序，取资源仍要使用原始索引。再搜 `xyz`，没有结果时应保留上一次选择。

<!-- preview -->

## 初始化选项和空值

模式只有几项时用 `UiComboBoxNode`。先 `SetItems(items, 0)` 再订阅 `SelectionChanged`，就能避开初次选中触发的回调。若要等玩家主动选择，省略第二个参数，`SelectedIndex` 为 −1，`SelectedText` 为 `null`，按钮显示 `Placeholder`。空数组也要使用 −1。

<!-- code: UiComboBoxNode, UiSearchComboBoxNode -->

`UiSearchComboBoxNode` 默认按忽略大小写的子串过滤。`SearchPlaceholder` 提示能搜什么，`NoResultsText` 提示空结果。只匹配开头可以设置 `box.Matches = (label, term) => label.StartsWith(term, StringComparison.OrdinalIgnoreCase);`。改完后再搜 `gold` 和 `icon`，比较结果。

## 两个控件共用一个弹层

将 `UiPopupLayerNode` 挂在能覆盖页面的父级上，放在滚动区域之外。下方两个框都指定同一个 `PopupLayer`。打开第二个时，已有弹层会先关闭。按钮能点却没弹出内容时，依次检查是否有选项、按钮能否获得焦点、所在 UI 根能否找到弹层。

<!-- code: UiPopupLayerNode -->

重新加载候选项时按资源 ID 查找新的选中索引。内容已经删除就传 −1，回调中也检查范围后再访问数组。[弹层与菜单](overlays) · [UI 索引](ui-api)
