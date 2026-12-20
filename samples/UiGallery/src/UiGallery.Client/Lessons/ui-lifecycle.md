## 从创建节点到卸载页面

用 Tab 在暂停菜单的三个按钮间移动。上方显示当前焦点的无障碍名称和按钮左上角在根节点中的坐标。滚动页面，再观察坐标变化。

<!-- preview -->

启动时 `UI.ScreenRoot.RootNode` 已经可以挂节点。简单的 HUD 直接挂到根，退出时移除拥有的子树。整屏菜单可以用 `UiScreenController` 集中持有控件、事件和资源，随页面进入、退出而更新。临时根可用 `UI.AddRoot(...)` 注册，释放 `UiRootHandle` 后从管理器移除。

`UiRoot` 持有根节点、视口和输入路由。要排查对齐和命中问题，可以在开发时打开 `DebugDrawEnabled`。布局完成后先看边框是否在预期位置，再看哪个节点接到了按下事件。

## 为什么滚动之后点不准

假设「购买」按钮在滚动列表里。按钮的 `Bounds` 描述它在父级内容里的位置。滚动改变了可见位置，直接拿 `Bounds` 和指针比较会漏掉父级偏移。按手上已有的坐标选择转换。

| 已有数据 | 要得到的数据 | 调用 |
| --- | --- | --- |
| 按钮左上角 | UI 根中的位置 | `button.LocalToRoot(UiPoint.Zero)` |
| `UiPointerEvent e` | 指针在按钮内的偏移 | `button.RootToLocal(e.Position)` |
| 宿主给出的屏幕像素 | 节点局部位置 | `button.ScreenToLocal(x, y)` |
| 节点局部矩形 | 给系统输入法的像素区域 | `button.LocalToScreenPixels(rect)` |

`GetAbsoluteBounds()` 返回根逻辑坐标中的包围框。屏幕转换还会计入视口和键盘避让。坐标正确却点不到时，查看父节点是否隐藏、禁用或裁剪了子项。纯装饰层可以设 `UiHitTestMode.None`，只想让子项接收事件时用 `ChildrenOnly`。

## 键盘、手柄与无障碍

用 `UiFocusScopeNode` 或节点的 `Navigation` 组织焦点。给菜单设 `DefaultFocus`，对模态区域按需开启 `TrapFocus`。`UiNavigationGroup` 可以组织同一区域的方向导航。对话框关闭后应回到原入口，把焦点恢复作为一次测试步骤。

图标控件填写 `AccessibleName`，动态信息有必要时填 `AccessibleDescription`，并保留可见焦点样式。用 Tab、方向键与确认键从头操作一次，再用手柄检查默认焦点和返回路径。宿主提供系统朗读时，可以通过 `Speech` 和 `Narration` 接入。

## 打开菜单并给第一个按钮焦点

这段代码放在打开暂停菜单的函数里，`menuFont` 是已有字体。保存入口焦点，再创建菜单。关闭后要恢复相同状态时切换 `Visible`，永久离开时移除子树。默认焦点设在容器创建完以后。用独立的 `UiScreenController` 时，也可以在控制器加入管理器后调用 `FocusDefault()`。

```csharp
var router = UI.ScreenInputRouter;
var previousFocus = router.FocusedNode;
var menu = UI.ScreenRoot.RootNode.Add(new UiFocusScopeNode
{
    TrapFocus = true,
    Layout = UiLayoutSpec.Fill()
});
var resume = menu.Add(new UiButtonNode { Text = "继续", Font = menuFont,
    Layout = UiLayoutSpec.Top(24, 24, 24, 48) });
menu.DefaultFocus = resume;
router.SetFocus(resume);
resume.Activated = _ =>
{
    UI.ScreenRoot.RootNode.RemoveChild(menu);
    if (previousFocus != null && router.CanFocus(previousFocus))
        router.SetFocus(previousFocus);
};
```

`TrapFocus` 约束焦点导航。要拦住背景点击，交给 [UiModalLayerNode](overlays) 管理。暂停玩法和清空待执行动作仍由游戏处理。

## 离开页面时做什么

暂时隐藏页面可以保留编辑内容。彻底离开时，取消页面任务，解除对 `Input.EventReceived` 或 `Localization.Changed` 等长寿命对象的订阅，移除子树，再释放页面单独持有的字体和资源租约。自定义节点覆写 `OnUnreachable()` 时记得调用基类。把页面打开再关三次，最后点击一次只应得到一次回调。

[标签与焦点预览](tabs) · [弹层与菜单预览](overlays) · [UI 索引](ui-api)
