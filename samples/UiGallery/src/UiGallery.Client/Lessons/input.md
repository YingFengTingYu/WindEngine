## 看一次输入经过哪些坐标

先移动鼠标或在预览上滑动，比较同一个点的像素坐标和逻辑坐标。然后按住「测试」按钮，观察 UI 的处理标志，松开后在「交互记录」查找 `Activated`。高分辨率设备上这两组坐标可能相差一倍。缩放恰好为 1、没有偏移时，两者会重合。

<!-- preview -->

`Input.EventReceived` 按顺序报告键盘、鼠标、触摸和重置等事件。UI 先处理，游戏收到的 `InputEvent.HandledByUI` 记录这一次是否被处理。鼠标移动与按下是不同的事件，按钮已激活后，下一次移动可能又显示「未处理」。

## 订阅一次，分清按下和持续

在 `OnInitialize` 中订阅 `Input.EventReceived += ReadInput;`，`OnDispose` 中用 `-=` 解除。键盘事件的 `PressedKeys` 是这条事件发生后的按键集合。按住右键，按下左键，再松开右键，集合会从右、左右、左依次变化。[Beacon](start-2d) 用左右键状态相减得到 1、0、−1。

持续移动也可以每一步查看 `Input.Keyboard`。一次性操作要记录从松开到按下的变化，在更新时消费。失去焦点或收到 `Reset` 时，清除自己保存的移动、拖动与待处理动作。仅靠松开事件收尾，切出窗口时容易漏掉。

## 手柄是按席位读取的

预览每次更新都会检查第一席。`Input.Gamepads` 有四个席位，编号从 0 开始。某些配置下键盘也能占用一席，想显示物理手柄状态时再检查 `IsKeyboard`。

```csharp
var first = Input.Gamepads[0];
if (first.IsConnected && !first.IsKeyboard)
{
    float x = first.LeftStick.X;
    if (Math.Abs(x) < 0.15f) x = 0;
    // x 表示水平方向的输入强度，交给移动逻辑。
}
```

上例只过滤一个轴。双轴移动可以用[圆形死区](input-routing)。需要倾斜控制时在支持的宿主开启 `EnableGravity`。`Input.Gravity` 可能为 `null`，表示没有样本，保留触屏或按键操作。读数单位是米每二次方秒，屏幕朝上平放时 Z 约为 `-InputDispatcher.StandardGravity`。

[动作、焦点与触控](input-routing) · [输入与手柄接口](../../../../../docs/wiki/输入界面与本地化.md#input)
