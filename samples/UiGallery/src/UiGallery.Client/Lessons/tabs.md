## 在三个页面之间保留设置

把「主显示器」改成「客厅电视」，切到「输入」，勾选「反转镜头」，再回「显示」。新名字应该还在。现在点「重置演示」，重新创建的页面会显示默认值。这能区分控件保存的临时状态和需要[写入存档](storage)的设置。

<!-- preview -->

## 添加页面

`UiTabViewNode.AddTab(title, page)` 持有页面，`SelectTab(index)` 切页。标签栏可用左右键切换，页内可用手柄肩键。切回旧页后看焦点和滚动位置是否恢复。

传给 `AddTab` 的页面必须还没有父节点。先用 `new` 创建一棵独立子树，把内部控件加好，再交给标签页。第一个页面自动选中。切换时容器隐藏原页面并显示目标页面，`SelectedPage` 可读出当前节点。

<!-- code: UiTabViewNode -->

## 焦点应该落在哪里

`UiFocusScopeNode` 将方向导航约束在一个范围内，可设置 `DefaultFocus` 和 `TrapFocus`。先在正常页面试 Tab，再打开小范围控件组理解焦点停留在哪里。

<!-- code: UiFocusScopeNode -->

焦点原本在标签容器内时，切换会尝试找回目标页上次聚焦的可用控件。找不到时查找默认焦点，再回退到页签。焦点停在页签栏时，按左右键会留在页签栏，方便连续切换。编辑文本时方向键还要留给光标。

需要从回调主动切换时，可调用 `tabs.SelectTab(1, action.InputRouter)`。先保证第二页已添加。反复选择同一页不会再次触发 `SelectionChanged`。

自定义页面可以用节点的 `UiNavigation` 提示焦点跳转方向，控件很多时用 `UiNavigationGroup` 组织。 [页面、焦点与无障碍](ui-lifecycle)
