## 标签页与局部焦点

`UiTabViewNode.AddTab(title, page)` 持有页面，`SelectTab(index)` 切页。标签栏可用左右键切换，页内可用手柄肩键。切回旧页后看焦点和滚动位置是否恢复。

<!-- code: UiTabViewNode -->

`UiFocusScopeNode` 将方向导航约束在一个范围内，可设置 `DefaultFocus` 和 `TrapFocus`。先在正常页面试 Tab，再打开小范围控件组理解焦点停留在哪里。

<!-- preview -->
<!-- code: UiFocusScopeNode -->

自定义页面可以用节点的 `UiNavigation` 提示焦点跳转方向，控件很多时用 `UiNavigationGroup` 组织。 [页面、焦点与无障碍](ui-lifecycle)
