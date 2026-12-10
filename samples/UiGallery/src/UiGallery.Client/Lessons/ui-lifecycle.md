## 从创建节点到卸载页面

启动时 `UI.ScreenRoot.RootNode` 已经可以挂节点。简单的 HUD 直接挂到根，退出时移除拥有的子树。整屏菜单可以用 `UiScreenController` 集中持有控件、事件和资源，随页面进入、退出而更新。临时根可用 `UI.AddRoot(...)` 注册，释放 `UiRootHandle` 后从管理器移除。

`UiRoot` 持有根节点、视口和输入路由。要排查对齐和命中问题，可以在开发时打开 `DebugDrawEnabled`。事件中的位置通常是 UI 逻辑坐标，用 `LocalToAbsolute` 或对应反向转换让视觉与命中用同一坐标系。

## 键盘、手柄与无障碍

用 `UiFocusScopeNode` 或节点的 `Navigation` 组织焦点。给菜单设 `DefaultFocus`，对模态区域按需开启 `TrapFocus`。`UiNavigationGroup` 可以组织同一区域的方向导航。对话框关闭后应回到原入口，把焦点恢复作为一次测试步骤。

图标控件填写 `AccessibleName`，动态信息有必要时填 `AccessibleDescription`，并保留可见焦点样式。用 Tab、方向键与确认键从头操作一次，再用手柄检查默认焦点和返回路径。宿主提供系统朗读时，可以通过 `Speech` 和 `Narration` 接入。

## 打开菜单并给第一个按钮焦点

场景保存一棵菜单子树。关闭后要恢复相同状态时切换 `Visible`，永久离开时移除子树。默认焦点设在容器创建完以后。用独立的 `UiScreenController` 时，也可以在控制器加入管理器后调用 `FocusDefault()`。

```csharp
var menu = UI.ScreenRoot.RootNode.Add(new UiFocusScopeNode
{
    TrapFocus = true,
    Layout = UiLayoutSpec.Fill()
});
var resume = menu.Add(new UiButtonNode { Text = "继续", Font = menuFont,
    Layout = UiLayoutSpec.Top(24, 24, 24, 48) });
menu.DefaultFocus = resume;
UI.ScreenInputRouter.SetFocus(resume);
resume.Activated = _ => ClosePauseMenu();
```

如果需要遮住游戏下面的 UI 输入，菜单可以由 `UiModalLayerNode` 承载。关闭时把焦点还给打开菜单的控件，避免手柄的下一次确认落到背景按钮上。

[标签与焦点预览](tabs) · [弹层与菜单预览](overlays) · [UI 索引](ui-api)
