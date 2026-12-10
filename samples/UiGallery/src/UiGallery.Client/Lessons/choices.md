## 从一组选项取一个值

先调用 `SetItems(items, selectedIndex)`，再处理 `SelectionChanged` 返回的原始索引。初始化选项时决定空值的处理；尚未选中、数据为空或清空选择时，读取 `SelectedIndex` 前检查范围。

选项少时用 `UiComboBoxNode`。列表长时用 `UiSearchComboBoxNode`，为它配置搜索占位文案和空结果提示。可以通过 `Matches` 接入自定义匹配。试着找 `gold`，确认后事件中的值仍能对应生成列表时的索引。

<!-- code: UiComboBoxNode, UiSearchComboBoxNode -->

下拉内容显示在 `UiPopupLayerNode`，可用 `PopupLayer` 指定页面的弹出层，放在滚动区域之外可避免被裁掉。

<!-- preview -->
<!-- code: UiPopupLayerNode -->

[弹层与菜单](overlays) · [UI 索引](ui-api)
