## 文本、数字和滑块

`UiTextInputNode.TextChanged` 会在内容改变时触发。单行表单用 `Submitted` 接收 Enter。打开 `Multiline` 后，Enter 插入换行，较宽的文本会软换行；`Text` 和剪贴板保留原段落。

<!-- code: UiTextInputNode -->

`UiNumericInputNode.Value` 用 `decimal`，适合步进值和精度敏感的设置。先 `SetRange(min, max)`，再设置 `Step` 和 `Value`。输入非法内容或越界值，提交时会还原或限制到边界。

<!-- code: UiNumericInputNode -->

`UiSliderNode` 适合靠拖动调节的范围。可以联动数字输入，靠 `SetValue(value, false)` 更新显示，避免双方反复触发。在下面的预览先输数字，再拉滑块。

<!-- preview -->
<!-- code: UiSliderNode -->

用 Tab 测试焦点，试试选中、撤销、软换行和输入法。文本编辑菜单在右键和长按时按输入设备使用不同的呈现方式。 [输入路由](input-routing)
