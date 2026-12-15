## 打开一次设置确认框

点击「打开对话框」，拖动标题栏，再按 Esc。重新打开并选「应用」。交互记录里应分别出现取消和应用。对话框打开期间，再点背后的菜单按钮，检查是否被模态层拦住。

<!-- preview -->

## 需要先回答的问题

`UiModalLayerNode` 展示必须先处理的界面，例如确认对话框。`UiDialogNode` 提供面板节点。要用控制器管理关闭结果与资源，可用 `UiDialogController`、`IUiDialog`。

下方是两种独立写法。`button` 是已有的入口按钮，`action.InputRouter` 属于它所在的 UI 根。调用 `PushModal` 时传入这个路由器和内容节点。弹层记录之前的焦点，关闭时通过同一个路由器调用 `PopTopModal`。

<!-- code: UiDialogNode, UiModalLayerNode -->

对话框中的「应用」先提交设置，「取消」只丢弃草稿。把 Esc 接到同一个取消函数，例如 `dialog.CancelRequested = _ => Close(false);`。若还允许通过返回键或点空白关闭，可在 `ModalPopped` 里做统一清理，避免不同入口重复提交。

## 围绕按钮展开的菜单

`UiPopupLayerNode` 放下拉选项、上下文菜单和工具提示。`UiContextMenu.AddItem` 绑定动作及可用条件，给目标节点的 `ContextMenu` 赋值后，可用右键、长按或对应的键盘命令打开。

<!-- code: UiPopupLayerNode, UiContextMenu -->

`UiToolTipNode` 放短的信息提示。失败或需要用户处理的结果，用 `UiInfoBarNode` 或明确的对话框，让内容有机会被读完。

<!-- code: UiToolTipNode -->

若菜单被截断，把弹出层从滚动内容移到页面外框，检查层级和锚点所属的 UI 根。预览里的「未启用的命令」由可用条件返回 `false`，试试按键和点击都无法执行它。

[页面与焦点](ui-lifecycle) · [下拉选项](choices) · [状态提示](feedback)
