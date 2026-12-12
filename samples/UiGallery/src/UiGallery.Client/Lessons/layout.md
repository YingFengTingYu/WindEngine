## 用容器处理位置

`UiPanelNode` 可画背景和边框，子项用 `UiLayoutSpec` 决定锚点、对齐和尺寸。用 `UiSafeAreaNode` 把顶栏和底部按钮避开刘海与手势区域。

<!-- code: UiPanelNode, UiSafeAreaNode -->

`UiStackPanelNode` 按一个方向排布子项。`UiWrapPanelNode` 放不下时换行，`UiGridPanelNode` 建等宽列；两者继承 `UiFlowPanelNode`，可调整间距和外边距。

调用 `SetChildIndex` 会改变堆叠和换行顺序。只想改变遮挡和点击优先级时使用 `ZIndex`。直接设置 `button.Layout.Width` 后，下次根节点更新会重新计算位置。共享同一份规格的节点会一起改变。

<!-- code: UiStackPanelNode, UiWrapPanelNode, UiGridPanelNode -->

`UiSplitViewNode.FirstPane` 和 `SecondPane` 放两栏内容。拖分隔条、观察 `Ratio`；用两栏各自的最小尺寸避免任一侧被挤光。`UiExpanderNode` 把子控件放在 `Content`，通过 `IsExpanded` 控制折叠。

<!-- preview -->
<!-- code: UiSplitViewNode, UiExpanderNode -->

[标签页与焦点](tabs) · [九宫格面板](media)
