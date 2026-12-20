## 给同一个动作接几种设备

先点「跳跃」，在方块升起时打开菜单。再点一次跳跃，观察菜单如何暂停运动、拦截新输入。关掉菜单后，方块会接着落回地面。

<!-- preview -->

把“移动”“确认”“返回”等动作放到玩法代码里。键盘和手柄各读取一套输入，再转换成同一个动作。例如方向键为 −1、0 或 1，摇杆先过死区再合并。持续输入每个固定步读取一次，点击或按下事件则排队消费一次。

例如让空格触发一次跳跃。`spaceDown` 和 `jumpPending` 是两个布尔字段。按住空格再按方向键会得到另一份键盘快照，因此需要比较前后状态。`menuOpen` 来自游戏自己的页面状态。

```csharp
void ReadJump(InputEvent input)
{
    if (input.Kind == InputEventKind.Reset)
    {
        spaceDown = jumpPending = false;
        return;
    }
    if (input.Kind != InputEventKind.Keyboard) return;
    bool down = !input.KeyboardState.IsKeyUp(KeyCode.Space);
    if (down && !spaceDown && !menuOpen && !input.HandledByUI)
        jumpPending = true;
    spaceDown = down;
}
```

在 `OnUpdate` 中取出 `jumpPending` 后立即清零，打开菜单时也清掉尚未消费的动作。布尔值会合并两步之间的多次点击。节奏游戏要保留每一次按下时，可改用队列并记录 `EnqueueTimestamp`。轮询手柄或按键不会自动套用事件上的 UI 标记，菜单打开期间还要暂停玩法输入。

## 指针与触摸

UI 路由把点交给命中的节点。需要跟随指针时，用触点 ID 和移动、抬起、取消状态完成一整段操作。不要拿物理窗口坐标直接和 UI 逻辑矩形碰撞。窗口缩放、边距和安全区都会影响换算。收到 `Reset` 后清掉移动键状态和拖动状态。`Invalid` 取消一根手指，`CanceledAll` 取消全部触点。

以拖动地图为例，鼠标和触点的原始位置是 drawable 像素，`LogicalPosition` 按该事件采样时的视口换算。排队期间若窗口发生变化，使用事件携带的结果可以避免拿新尺寸解释旧坐标。

1. 按下时检查 `!input.HandledByUI && input.IsInsideViewport`，再记下触点 ID 和逻辑起点。这样落在留边上的触摸不会选中地图。
2. 只更新已接手的触点。触摸有前一位置时，用 `LogicalPosition - PreviousLogicalPosition` 算增量。鼠标拖动自己保存上一位置。
3. 移出内容区后仍处理释放和取消。`CancelMouse` 结束鼠标拖动，触点取消按 ID 清理。若在函数开头就过滤所有越界事件，拖动可能一直停不下来。

UI 控件收到的 `UiPointerEvent.Position` 属于 UI 根，转换到控件内部看[页面坐标](ui-lifecycle)。

## 设摇杆死区和振动

摇杆放手后可能还有很小的偏移。`GetGamepad` 可以先套一圈死区，再把过滤后的 `LeftStick` 交给移动逻辑。`Gamepads` 是原始四席位的状态，适合显示设备连接和按钮图标。

```csharp
var pad = Input.GetGamepad(0, new StickDeadZone(GamepadDeadZone.Circular, .18f));
if (pad.IsConnected && !pad.IsKeyboard)
    MovePlayer(pad.LeftStick.X, pad.LeftStick.Y);

// 只在命中那一刻触发。宿主或玩家设置关闭时会返回 false。
Input.SetGamepadVibration(0, .35f, .65f, TimeSpan.FromMilliseconds(160));
```

`GetGamepadCapabilities(0).Rumble` 可以用来决定是否显示手柄振动设置。别在每一帧重复触发振动，否则会不断重置持续时间。

## 读触屏手势

初始化时启用关心的手势。逻辑更新里用 `TryRead` 把当前排队的事件读完。`TouchGesture.Position` 已经是游戏逻辑坐标，直接读 `Input.Touches` 时拿到的则是 drawable 坐标。

```csharp
Input.Gestures.Enabled = TouchGestureKind.Tap | TouchGestureKind.Pinch;

// OnUpdate
while (Input.Gestures.TryRead(out var gesture))
{
    if (gesture.Kind == TouchGestureKind.Tap)
        SelectAt(gesture.Position);
    else if (gesture.Kind == TouchGestureKind.Pinch)
        Zoom(gesture.Position, gesture.SecondPosition, gesture.Delta, gesture.SecondDelta);
}
```

`Hold`、`DoubleTap` 和 `Flick` 也可按需加入。要做自定义拖动时，从原始触点的 ID 跟踪起点、移动和取消。

[设备状态预览](input) · [UI 焦点](ui-lifecycle) · [拖放](drag)
