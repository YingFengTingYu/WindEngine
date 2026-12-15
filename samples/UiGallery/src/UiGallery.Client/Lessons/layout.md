## 把设置页拆成两栏

先拖动预览中间的分隔条。左上六个按钮始终等宽，左下的设备名称各有自己的宽度。右侧展开「更多布局信息」，「读取窗口安全区」会被向下推。三种变化分别由网格、换行和堆叠容器处理。

<!-- preview -->

## 从外框算起

`UiPanelNode` 可画背景和边框，子项用 `UiLayoutSpec` 决定锚点、对齐和尺寸。用 `UiSafeAreaNode` 把顶栏和底部按钮避开刘海与手势区域。

`UiLayoutSpec.Top(16, 12, 16, 40)` 表示左、上、右边距和高度。在宽 360、无额外内边距的普通面板里，控件宽 328。若希望按钮始终宽 96 并贴在右上角，用 `TopRight(16, 12, 96, 40)`。位置都相对于父容器，嵌套时无需加上父节点的屏幕坐标。

<!-- code: UiPanelNode, UiSafeAreaNode -->

## 内容多了怎样换行

`UiStackPanelNode` 按一个方向排布子项。`UiWrapPanelNode` 放不下时换行，`UiGridPanelNode` 建等宽列。两者继承 `UiFlowPanelNode`，可调整间距和外边距。

例如下方网格设 `Columns = 0` 自动算列数，最小列宽 90、列距 8。三列至少需要 286 个单位。将可用宽度压到 280，第三项就移到下一行。上下间距和每行高度也要计入面板高度。

调用 `SetChildIndex` 会改变堆叠和换行顺序。只想改变遮挡和点击优先级时使用 `ZIndex`。直接设置 `button.Layout.Width` 后，下次根节点更新会重新计算位置。共享同一份规格的节点会一起改变。

<!-- code: UiStackPanelNode, UiWrapPanelNode, UiGridPanelNode -->

`UiSplitViewNode.FirstPane` 和 `SecondPane` 放两栏内容。拖分隔条、观察 `Ratio`。用两栏各自的最小尺寸避免任一侧被挤光。`UiExpanderNode` 把子控件放在 `Content`，通过 `IsExpanded` 控制折叠。

<!-- code: UiSplitViewNode, UiExpanderNode -->

## 定位一次错误布局

先检查父级实际交给子项的空间。两栏的最小宽度加上分隔条都放不下时，考虑纵向排列或滚动。再检查是否给多个孩子复用了同一个可变的 `UiLayoutSpec`。最后在根节点完成布局后读取 `Bounds`，刚改完属性时可能还是上一轮的值。

写自己的控件时，内容尺寸变化调用 `InvalidateMeasure()`，只挪位置用 `InvalidateArrange()`，只改颜色用 `InvalidateVisual()`。不要在测量时反复把临时宽度写回共享规格。更多细节见[控件树与布局](../../../../../docs/UI控件树与布局.md)。

[标签页与焦点](tabs) · [九宫格面板](media)
