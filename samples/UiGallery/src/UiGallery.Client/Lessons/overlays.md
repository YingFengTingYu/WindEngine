## 用弹层承载不同的交互

`UiModalLayerNode` 展示必须先处理的界面，例如确认对话框。`UiDialogNode` 提供面板节点；要用控制器管理关闭结果与资源，可用 `UiDialogController`、`IUiDialog`。

<!-- code: UiDialogNode, UiModalLayerNode -->

`UiPopupLayerNode` 放下拉选项、上下文菜单和工具提示。`UiContextMenu.AddItem` 绑定动作及可用条件，给目标节点的 `ContextMenu` 赋值后，可用右键、长按或对应的键盘命令打开。

<!-- code: UiPopupLayerNode, UiContextMenu -->

`UiToolTipNode` 放短的信息提示。失败或需要用户处理的结果，用 `UiInfoBarNode` 或明确的对话框，让内容有机会被读完。

<!-- code: UiToolTipNode -->

在预览里打开一次确认框，再用取消键退出，检查焦点有没有回来。 [页面与焦点](ui-lifecycle)

<!-- preview -->
