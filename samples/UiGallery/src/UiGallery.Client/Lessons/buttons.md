## 把一个操作和两个设置分开

预览左侧有普通按钮、背景音乐开关和帧率复选框，右侧是画面质量。依次操作它们，再展开「交互记录」。这里记录的是控件状态，试听请到[音频课](audio)。

<!-- preview -->

## 按一下，执行一次

用 `UiButtonNode.Activated` 接收确认。鼠标、触屏、键盘和手柄走同一个入口。给「应用」按钮绑定保存逻辑后，避免再在鼠标抬起事件里保存一次。图标按钮补上 `AccessibleName`，例如「保存画面设置」。

<!-- code: UiButtonNode -->

## 保持开或关

`UiToggleNode` 适合立即切换背景音乐，`UiCheckboxNode` 适合在提交前勾选多项。读取用 `IsChecked`，写入用 `SetChecked`。回调接收变更后的布尔值，重复设置相同值不会再次通知。

<!-- code: UiToggleNode, UiCheckboxNode -->

打开设置页时从存档回填 `check.SetChecked(saved, notify: false)`。这样可以先恢复画面，避免把初始化当成玩家操作。若想等玩家按「应用」再保存，直接在按钮回调中读取 `check.IsChecked`。若即时生效，就在 `CheckedChanged` 里应用新值。

## 一组只选一个

按顺序调用 `AddOption`，再设置 `SelectedIndex`。预览里「性能优先」「均衡」「画质优先」分别是 0、1、2。下方简化片段只有两个选项。保存时用稳定的设置值，避免下次增加「均衡」之后把旧索引解释成另一档。

<!-- code: UiRadioGroupNode -->

试着把初始化放在订阅之前，然后只切换一次。`SelectionChanged` 应只记录玩家选择的那一次变化。[下拉选择](choices) · [保存设置](storage) · [UI 索引](ui-api)
