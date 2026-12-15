## 从一段代码找到导入

例如 `page.Add(new UiButtonNode { Layout = UiLayoutSpec.Fill() })` 用到了两组类型。`UiButtonNode` 在 `WindEngine.UI.Controls`，`UiLayoutSpec` 在 `WindEngine.UI.Layout`。文件中还声明了 `UiNode page` 时，补上 `WindEngine.UI.Core`。要试完整上下文，先打开[计数面板](ui)。

## 查控件

类型按职责放在 `WindEngine.UI` 下。节点和根使用 `.Core`，布局规格使用 `.Layout`，点和矩形使用 `.Geometry`。按钮和文字使用 `.Controls`，面板使用 `.Containers`，列表和滚动分别使用 `.Collections` 与 `.Scrolling`。导航命令、弹层和样式分别使用 `.Input`、`.Overlays` 和 `.Styling`。

| 类型 | 用途与预览 |
| --- | --- |
| `UiNode`、`HoverableUiNode` | 节点基类和悬停交互。自定义节点可覆写绘制和事件处理。[界面入门](ui) |
| `UiPanelNode`、`UiStackPanelNode`、`UiFlowPanelNode`、`UiWrapPanelNode`、`UiGridPanelNode`、`UiSplitViewNode`、`UiSafeAreaNode` | 面板、堆叠、流式布局、换行、网格、分栏和安全区。[容器布局](layout) |
| `UiButtonNode`、`UiToggleNode`、`UiCheckboxNode`、`UiRadioGroupNode`、`UiHyperlinkNode` | 动作、布尔状态、互斥选择和链接。[按钮与选择](buttons) · [文字控件](text) |
| `UiComboBoxNode`、`UiSearchComboBoxNode` | 用原列表索引返回选中项，可加过滤框。[下拉选择](choices) |
| `UiSliderNode`、`UiNumericInputNode`、`UiTextInputNode` | 范围、数值和可编辑文字。[文本与数值输入](editing) |
| `UiScrollViewNode`、`UiScrollbarNode`、`UiListNode`、`UiVirtualListNode` | 滚动容器、滚动条、标准列表和复用行的列表。[列表与滚动](lists) |
| `UiTreeViewNode`、`UiDataGridNode` | 分层节点、表格数据与表头排序。[树形与表格](data) |
| `UiExpanderNode`、`UiTabViewNode`、`UiFocusScopeNode` | 折叠区、标签页和局部焦点。[容器布局](layout) · [标签页与焦点](tabs) |
| `UiModalLayerNode`、`UiPopupLayerNode`、`UiDialogNode`、`UiContextMenu`、`UiToolTipNode` | 模态窗口、弹出层、菜单和悬停提示。[弹层与菜单](overlays) |
| `UiProgressBarNode`、`UiProgressRingNode`、`UiInfoBarNode`、`UiToastLayerNode`、`UiSeparatorNode` | 进度、加载、通知与分隔线。[状态反馈](feedback) |
| `UiLabelNode`、`UiTextNode`、`UiMarkdownNode` | 普通标签、文字布局和富文本文档。[文字排版](text) · [Markdown](markdown) |
| `UiImageNode`、`UiNineSlicePanelNode`、`UiVideoNode` | 静态图像、自适应边框和视频画面。[图像与视频](media) |
| `UiDragDropBehavior`、`UiDropContext` | 设置拖动载荷、判断目标和处理放下事件。[拖放](drag) |
| `SpineNode` | 在界面上显示骨骼动画，需另外引用 Spine 包，并有适用的 Spine Editor 许可。[Spine 课](spine) |

## 找布局和运行时工具

- `UiLayoutSpec` 描述锚点、边距和尺寸约束。`UiPoint`、`UiSize`、`UiRect`、`UiThickness` 配合布局。`UiTransform` 表示缩放和平移。节点的 `LocalToRoot` 转为根坐标，`LocalToScreen` 转为屏幕像素。
- `UiStyle`、`UiMarkdownStyle` 配置控件与文档的外观。`UiTreeItem` 和 `UiDataGridColumn` 是控件的数据定义。
- `UiManager`、`UiRoot`、`IUiRootHost`、`UiViewport`、`UiServices` 管理界面树和宿主。`UiRootHandle`、`UiScreenNodeHandle` 持有可移除的注册项。
- `UiScreenController`、`IUiDialog`、`UiDialogController` 处理整屏页面与对话框生命周期。
- `UiInputRouter`、`UiActionContext`、`UiPointerEvent`、`UiNavigation`、`UiNavigationGroup` 用于路由、命令和焦点。`UiHitTestMode` 决定节点及其子树是否参与命中。
- `FolderFileDialogs` 提供目录形式的文件选择实现，业务代码通常通过 `Application.Interaction` 接入[系统文件操作](system-services)。

## 按现象查问题

| 现象 | 先检查 |
| --- | --- |
| 文字改了，容器尺寸仍旧 | 自定义控件内容影响自然尺寸时调用 `InvalidateMeasure()`，等下一次布局再读 `Bounds`。[布局](layout) |
| 图标能看见却点不到 | 确认 `Clickable`、祖先的 `HitTestMode` 和命中顺序。[命中与焦点](ui-lifecycle) |
| 软键盘挡住输入栏 | 让表单可滚动，底部输入栏可设 `DockAboveKeyboard`。[编辑](editing) |
| 滚动以后某行显示旧值 | 检查复用时是否覆盖所有行状态，数据变化后按需刷新。[虚拟列表](lists) |

[页面、焦点与无障碍](ui-lifecycle) · [UI 源码](../../../../../src/WindEngine/UI)
