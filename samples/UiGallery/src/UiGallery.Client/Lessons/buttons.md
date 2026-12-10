## 给动作和选项选控件

`UiButtonNode.Activated` 接收确认动作。鼠标点击、触屏和键盘确认都能走到同一个回调。按钮文本说明动作，图标按钮补一个 `AccessibleName`。

<!-- code: UiButtonNode -->

`UiToggleNode` 用于长期保持的开关状态，`UiCheckboxNode` 适合表单中的独立选项。读写 `Checked` 或调用 `SetChecked`，用 `CheckedChanged` 保存新值。打开或关闭选项后，可以展开预览下方的「交互记录」查看变化。

<!-- code: UiToggleNode, UiCheckboxNode -->

`UiRadioGroupNode.AddOption` 添加互斥项。通过 `SelectedIndex` 初始化选中项，通过 `SelectionChanged` 读回索引。绑定数据时让索引指向稳定的选项顺序。

<!-- preview -->
<!-- code: UiRadioGroupNode -->

[下拉选择](choices) · [UI 索引](ui-api)
