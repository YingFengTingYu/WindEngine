## 给同一个动作接几种设备

把“移动”“确认”“返回”等动作放到玩法代码里。键盘和手柄各读取一套输入，再转换成同一个动作。例如方向键为 −1、0 或 1，摇杆先过死区再合并。持续输入每个固定步读取一次，点击或按下事件则排队消费一次。

带文本输入或菜单的场景，让 UI 拥有键盘与手柄焦点。游戏动作根据当前页面和 `InputEvent.HandledByUI` 决定是否接收。菜单里的确认键如果同时打出一发子弹，检查菜单和游戏是不是都消费了同一个事件。

## 指针与触摸

UI 路由把点交给命中的节点。需要跟随指针时，用触点 ID 和移动、抬起、取消状态完成一整段操作。不要拿物理窗口坐标直接和 UI 逻辑矩形碰撞；窗口缩放、边距和安全区都会影响换算。收到 `Reset` 后清掉移动键状态和拖动状态。`Invalid` 取消一根手指，`CanceledAll` 取消全部触点。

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
