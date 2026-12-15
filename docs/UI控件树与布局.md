# UI 控件树与布局

从 `0.1.0-dev.71` 起，UI 类型随原有 `WindEngine` 包发布，完整类型名发生变化。升级引用后请重新编译项目，包括自定义控件、平台入口和测试。使用仓库的 `build/pack-local.ps1` 生成本地开发包。引用 `*-dev.*` 的项目可用 `-p:WindEngineVersion=0.1.0-dev.71` 固定本次验证版本。

## 替换旧导入

将原来的 `using WindEngine.UI;` 换成实际用到的子命名空间。限定名也要更新，例如 `WindEngine.UI.Geometry.UiThickness`。

| 命名空间 | 常用类型 |
| --- | --- |
| `WindEngine.UI.Core` | `UiNode`、`UiRoot`、`UiManager`、`UiServices`、页面控制器与句柄 |
| `WindEngine.UI.Layout` | `UiLayoutSpec`、`UiHorizontalAlignment`、`UiVerticalAlignment`、`UiOrientation` |
| `WindEngine.UI.Geometry` | `UiPoint`、`UiSize`、`UiRect`、`UiThickness`、`UiTransform`、`UiViewport` |
| `WindEngine.UI.Containers` | 面板、堆叠、换行、网格、安全区、分栏、标签页、焦点作用域 |
| `WindEngine.UI.Controls` | 按钮、文字、输入、图片、视频、下拉框、进度与状态栏 |
| `WindEngine.UI.Collections` | `UiListNode`、`UiVirtualListNode`、`UiTreeViewNode`、`UiDataGridNode` |
| `WindEngine.UI.Scrolling` | `UiScrollViewNode`、`UiScrollbarNode` |
| `WindEngine.UI.Styling` | `UiStyle`、`UiMarkdownStyle` |
| `WindEngine.UI.Input` | `UiInputRouter`、`UiHitTestMode`、指针事件、命令、焦点导航与拖放 |
| `WindEngine.UI.Overlays` | 对话框、弹层、上下文菜单、工具提示、通知层与文件对话框 |

原有文本编辑和无障碍树投影分别在 `UI.TextEditing` 和 `UI.Accessibility` 内部实现。应用仍用 `UiTextInputNode`、`AccessibleName` 和 `GetAccessibilityInfo()`。字体与文字排版见 [Fonts 与 Text](字体与文字排版.md)。

## 节点顺序和布局

```csharp
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

var panel = new UiWrapPanelNode();
var a = panel.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(20, 10) });
var b = panel.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(30, 10) });
var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
root.UpdateViewport(120, 40);
panel.SetChildIndex(b, 0);
b.Layout.Width = 45;
root.Update();
Console.WriteLine((b.Bounds.X, a.Bounds.X)); // (0, 45)
```

- `Add` 和 `AddChild` 会从原父节点移除子树。不能把自己或祖先挂到自己下面。移除时会调用 `OnUnreachable`，覆写时要调用基类方法。
- `SetChildIndex` 改变布局顺序和同一层级的先后顺序。`ZIndex` 只改变绘制与命中优先级。按层级从低到高绘制，层级相同时后一个子项在上方，命中按相反方向查找。
- `UiLayoutSpec` 保持可变。直接赋值和 `WithMargin` 等方法都会通知所有共享者。若要独立调整各行尺寸，请逐行创建规格。替换 `Layout` 会解除旧关联。相同属性值不会触发新一轮布局。
- `Offset` 只请求排列。尺寸、锚点、边距、显隐和影响内容尺寸的变更会请求测量与排列。下一次根节点更新或绘制时会完成处理。单独使用节点时仍由宿主调用 `Measure` 和 `Arrange`。
- 自定义控件应在影响自然尺寸的内容改变时调用 `InvalidateMeasure()`，只改变位置时调用 `InvalidateArrange()`，只改变颜色时调用 `InvalidateVisual()`。通过 `CollectLayoutFonts` 报告测量用的字体。相同约束下，干净的子树会跳过回调，请把每帧工作放在更新逻辑中。
- 容器应直接给子节点传递本次可用尺寸。不要把临时约束写回共享规格。布局期间新产生的请求会在根节点内继续处理，重入的视口更新会合并。递归测量同一节点或连续 16 轮仍不稳定会抛出 `InvalidOperationException`。
- 虚拟列表按槽位宽度与 `ItemHeight` 测量复用行。绑定回调应覆盖每一项独有的显示状态。数据变化后调用 `RefreshItems()`，避免在每次绑定时无条件重置整个列表。

## 坐标与输入

`Bounds` 在父级内容坐标中。`GetParentTransform()` 包含父级滚动偏移，映射到父视口。`GetAbsoluteTransform()`、`GetAbsoluteBounds()`、`LocalToRoot` 和 `RootToLocal` 使用根的逻辑单位，与 `UiPointerEvent.Position`、`HitTest` 一致。子控件裁剪在根坐标中计算。

`LocalToScreen`、`ScreenToLocal` 和 `LocalToScreenPixels` 包含宿主、视口、键盘避让和屏幕映射。矩形向外取整，适合原生光标和输入法。只在窗口逻辑坐标与根坐标之间换算时，原 `UiViewport.WidgetToScreen`、`ScreenToWidget` 分别改为 `WidgetToRoot`、`RootToWidget`，可传入键盘偏移。

自定义滚动容器将原 `GetChildrenRenderOffset()` 覆写改为在偏移变化时设置受保护的 `ChildrenRenderOffset`。将 `ClipChildren` 覆写为 `true` 可把子项绘制裁剪到容器范围。

## 回归检查

```powershell
dotnet run --project tests/WindEngine.Tests -c Release -- --ui-layout
dotnet run --project tests/WindEngine.Tests -c Release -- --ui-profile
dotnet run --project tests/WindEngine.Tests -c Release -- --font-profile
```

性能样本包含 32 行、每行 32 个叶节点。预热后分别重复布局、切换一个叶节点的可见性、执行命中测试各 1,000 次，记录测量、排列、当前线程分配和用时。跨版本比较请使用同一台机器、同一个 .NET 运行时和相同的分层编译设置。

## 自管输入循环

在 UI 所在线程调用 `ui.GetInputContext()` 取得当前快照。查询不会选择备用根或启动输入法。`SelectedRoot` 是已经选择的根，`InputRoot` 还考虑了窗口隐藏或移除后的回退。用 `ActiveScope` 和 `FocusedNode` 判断导航目标，用 `Modal` 判断是否有模态窗口。切页结束后可调用 `ui.RestoreFocus()`，优先保留有效焦点。朗读目标和编辑器分别由 `AccessibilityFocus` 与 `TextInput` 给出。输入法组字期间 `IsComposing` 为真，应暂停宿主的键盘模拟手柄逻辑。命中编辑器时向 `HitTestFocusedTextInput(x, y)` 传入逻辑坐标。

使用标准 `InputDispatcher` 时，按 `InputEvent.HandledByUI` 处理当前事件。自行投递触摸时使用 `HandleTouchBegan(touch, inside)`，已捕获的越界移动、结束和取消仍需投递。每轮 UI 触摸的首指为主指，先抬起时其他手指保持原标记。所有触点结束或取消后开始下一轮。

`ui.TryGetTouch(touch.IdEnt, out var state)` 按完整的 64 位宿主 ID 查询。`false` 表示 UI 未接管。`state.IsBlocked` 表示被遮罩拦截，此时没有接收根和控件。正常路由时 `Root` 是所属根，`CapturedNode` 是当前捕获控件或拖放源，可能为空。`LogicalPosition` 是宿主传入的逻辑坐标，`RootPosition` 是最近一次派发到根的坐标。`UiPointerEvent.TouchId` 保留原 ID，`PointerId` 是本次接触期间稳定的 int 编号，可查询 `root.InputRouter.ActiveTouchPositions`。独立调用 `UiRoot.TouchBegan` 的触点由该根单独管理，同一触摸只投递一次。

## 手柄导航和提示

给页面或弹窗设置 `GamepadCommandRequested`，返回 true 表示已处理当前 `GamepadCommand`。只有活动范围接收命令。配置 `GamepadAnalogRequested` 后，左摇杆交给该回调连续处理。右摇杆优先触发可用的 `GamepadRightStickActionTarget` 一次，否则翻动 `GamepadScrollTarget`，两者都不会切换焦点。手柄切换、重连或切页后需先回中。

`GamepadShortcut` 是绘制用的 `GamepadHint`。可设置 `GamepadShortcutProvider` 动态返回提示或 null。实际按键逻辑写在命令回调里。`GamepadHintBounds` 提供根内坐标，滚动裁剪、位置和大小由渲染器及 `GamepadHintPlacement`、`GamepadHintIconSize` 控制。图标表和文字字体从 `ui.Services.GamepadButtons` 与 `HintFont` 取得。可用 `ui.DrawGamepadHintStrip` 绘制独立提示栏。

`ui.LastInputMethod` 区分指针、键盘、实体手柄和键盘模拟手柄。使用 `GamepadHintsVisible`、`GamepadHintsUseKeyboard` 和 `GamepadHintType` 查询绘制状态。标准分发会自动更新这些状态。宿主自行处理事件时，可调用 `NotifyPointerInput`、`NotifyKeyboardInput`、`RememberGamepadInput`、`ForgetGamepadInput` 和 `RefreshGamepadFocus`。编辑器持有焦点时不会将模拟手柄按键再发给页面。

为相关控件的 `Navigation.Group` 共享一个 `UiNavigationGroup`，用 `Contains` 判断归属。进入子组时父组也会记住焦点。设置 `LastFocusedNode` 可指定组内目标，赋 null 可清除该组的记忆。

## 自定义控件动作

通过目标所在的 `UiInputRouter` 触发操作。路由器会检查当前输入根、活动范围，以及目标和父节点的可见性与启用状态。

| 调用 | 行为 |
| --- | --- |
| `router.Activate(target)` | 执行控件的 `OnActivate` 和相应回调，适用于已处理按下事件的控件 |
| `router.PressAndActivate(target)` | 先执行按下回调，再激活目标，不主动移动焦点。按下期间目标失效则停止 |
| `router.RouteCommand(target, command, scope)` | 从指定目标向上派发，到 scope 为止。省略 scope 时使用活动范围，不触发默认焦点移动 |
| `router.HandleCommand(command, scope)` | 限制命令冒泡和焦点移动。可用范围必须位于当前活动范围内 |

例如页面需要先处理翻页键，可将命令直接交给页面，保持内部列表的焦点和滚动位置。

```csharp
page.GamepadCommandRequested = (router, command) => command switch
{
    GamepadCommand.MovePrevious or GamepadCommand.PageUp => router.RouteCommand(page, UiCommand.PageUp),
    GamepadCommand.MoveNext or GamepadCommand.PageDown => router.RouteCommand(page, UiCommand.PageDown),
    GamepadCommand.AlternateAction => router.PressAndActivate(detailsButton),
    _ => false
};
detailsButton.GamepadShortcut = new GamepadHint(GamepadGlyph.Alternate);
```

弹窗内的命令不能冒泡到背景页面。返回和取消仍交给所属模态层处理。游戏侧收到已处理的命令后应停止分发。
