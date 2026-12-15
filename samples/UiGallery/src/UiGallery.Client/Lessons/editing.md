## 把草稿和提交分开

先在「玩家名称」里输入中文，用输入法选词，然后按 Enter 提交。再到多行备注里按 Enter、撤销并粘贴一段长文字。展开「交互记录」，比较单行的提交结果和多行的长度变化。

<!-- preview -->

`UiTextInputNode.TextChanged` 适合刷新字数提示和校验信息。`Submitted` 适合确认单行表单。启用 `Multiline` 后，Enter 会插入换行，自动折行只改变显示。把长段落复制出来，原文中不会多出软换行符。回填已有存档时用 `name.SetText(savedName, notify: false)`，避免触发自动保存。

<!-- code: UiTextInputNode -->

玩家名称限制为 16 个字素。把带有家庭 emoji 的长名字粘贴进去，看看超限提示。点右侧的清空按钮，再按 Ctrl+Z 恢复。在多行备注中选中一段文字后可以拖动它，按住 Ctrl 拖动可复制。

聊天栏可将换行和发送分开。高度由内容决定时，记得给布局留出自动测量的空间。

```csharp
var chat = new UiTextInputNode
{
    Font = font, Layout = new UiLayoutSpec { Width = 320 },
    Multiline = true, MinLines = 1, MaxLines = 5,
    SubmitOnEnter = true, AcceptsShiftEnter = true,
    ReturnKeyType = WindEngine.Input.TextReturnKeyType.Send
};
```

在 `Submitted` 中处理发送。输入法选词时，键盘 Enter 和手柄确认都不会提交半成品。

## 让数字框和滑块共用音量

把下面两个片段按顺序放进同一方法。先确定上下限和初值，再连接回调。`UiNumericInputNode.Value` 是 `decimal`，`UiSliderNode.Value` 是 `double`，在两端交换数据时显式转换。

<!-- code: UiNumericInputNode, UiSliderNode -->

从数字框提交时，`slider.SetValue(value, false)` 只更新滑块。反过来拖动滑块时，赋值给 `number.Value`，可以沿用数字框的变更回调保存设置。这样不会在两个控件之间反复发送通知。

| 试着输入 | 提交后的结果 |
| --- | --- |
| `abc` | 还原到上一次有效值，`Commit()` 返回 `false` |
| `130` | 格式有效，超出上限后限制为 100 |
| `63` | 数字框保留 63，步长为 5 的滑块会对齐到 65 |

`Step` 控制数字框加减按钮和方向键的步幅。若不允许输入任意整数，可在提交时统一取整再回填，或让滑块连续变化。编辑中按 Esc 可以放弃未提交的数字。

## 键盘弹出后还要能看见光标

宿主上报虚拟键盘高度后，引擎会先尝试滚动输入框所在的 `UiScrollViewNode`。编辑框在对话框里时，优先调整对话框。聊天输入栏可以把输入框和发送按钮放在同一个底栏，让它们一起移动。下面是独立的底栏示例。

```csharp
var bar = page.Add(new UiPanelNode
{
    Layout = UiLayoutSpec.Bottom(12, 8, 12, 48),
    DockAboveKeyboard = true
});
bar.Add(new UiTextInputNode
{
    Font = font, Placeholder = "输入消息",
    Layout = UiLayoutSpec.Stretch(0, 0, 96, 0)
});
bar.Add(new UiButtonNode
{
    Font = font, Text = "发送",
    Layout = UiLayoutSpec.TopRight(0, 0, 88, 48)
});
```

若编译时提示找不到 `DockAboveKeyboard`，按[开发环境课](development)核对包版本和本地缓存。

在触屏设备把焦点放到页面最后一个输入框，试试换行、手动滚动、收起键盘和再次点入。若整个页面跳了两次，检查是否又手动减了一次键盘高度。[页面坐标](ui-lifecycle) · [输入路由](input-routing) · [Unicode 编辑](text)
