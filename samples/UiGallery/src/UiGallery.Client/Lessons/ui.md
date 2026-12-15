## 给 Beacon 加一个计数面板

先在预览中点两次「发送信号」，再按 Tab 移到「清零」并确认。数字应从 2 回到 0。拉宽窗口，观察两枚按钮如何跟随面板占满可用宽度。

<!-- preview -->

## 在游戏里搭同一棵树

打开 [2D 练习](start-2d) 的 `FirstGame.cs`，在文件顶部加入下面三个命名空间。UI 随 `WindEngine` 主包提供。

```csharp
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Layout;
```

把下一段放在 `OnInitialize` 末尾，保留原来的 `captionFont = Fonts.Create(20)`。运行后左上角仍有操作提示，下面多出计数和两个按钮。每帧创建节点会不断叠加控件，因此只在进入页面时建一次。

<!-- code -->

按添加顺序读这几层。

1. `UI.ScreenRoot.RootNode` 是应用已有的屏幕根。`Add` 把节点挂到树上并返回它，方便继续加子项。
2. `UiSafeAreaNode` 把内容放在安全区里。`Top(16, 64, 16, 160)` 让面板左右各留 16，上方留 64，高 160。单位跟随界面缩放。
3. 纵向 `UiStackPanelNode` 负责排列。三个子项的高度共 128，两道间距共 16，能放进 160 的面板。加第四个按钮时先给面板留够高度，或换成[滚动布局](lists)。
4. 两个 `Activated` 回调共享同一份 `count` 和 `label`。赋值给 `label.Text` 后控件自行更新。引擎在场景之后绘制 UI，游戏无需在 `OnDraw` 里重复画标签。

## 把其他控件片段放进来

后续课程的 `page` 指父容器，`font` 指页面持有的字体。保留上例中定义 `page` 和 `font` 的两行，用某个控件片段替换从 `var stack` 开始的代码即可。多个独立片段可能使用相同变量名或相同位置，把它们放进不同容器再组合。遇到找不到类型，先查[控件索引](ui-api)。

练习一下，把「清零」改为「回到中心」。在回调里执行 `previous = position = .5;`，松开方向键再点它，信标应该立刻归位。配合[输入路由](input-routing)检查键盘操作是否也触发了游戏动作。

## 继续练习

- 想做设置页，依次看[布局](layout)、[按钮与选择](buttons)、[输入框和滑块](editing)、[下拉搜索](choices)与[标签页](tabs)。
- 想做物品栏，先看[列表](lists)、[树和表格](data)，再接[拖放](drag)、[弹层](overlays)与[提示](feedback)。
- 想做帮助页，先选[文字控件](text)、[Markdown](markdown)或[图文和视频](media)。需要整页切换时查看[焦点、无障碍与卸载](ui-lifecycle)。
