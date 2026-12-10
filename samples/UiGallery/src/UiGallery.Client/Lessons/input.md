## 把设备输入转成游戏动作

`Input.EventReceived` 依次给出键盘、鼠标和触摸事件。下面可以直接查看这些状态。键盘的 `PressedKeys` 是该条事件发生后的快照。鼠标和触摸里有位置和按下、移动、抬起等状态。两个手指同时操作时，用触点 ID 分别维护拖动。

<!-- preview -->

按住左键对应持续移动，按下一次确认键对应触发一次。一次按下如果发生在两个逻辑步之间，可以先排队，等 `OnUpdate` 取走。窗口失焦或收到 `Reset`，清理游戏保存的按键和拖动状态。

```csharp
var first = Input.Gamepads[0]; // 也可以读取席位 1、2、3
if (first.IsConnected)
{
    float x = first.LeftStick.X;
    if (Math.Abs(x) < 0.15f) x = 0;
    // 把 x 交给游戏自己的移动逻辑。
}
```

菜单可以用 UI 路由处理焦点、拖放和点击。有多个玩家时按设备席位分配角色。要读取重力，在宿主启用相应配置和权限，再检查 `Input.Gravity` 是否返回样本。

[输入与手柄接口](../../../../../docs/wiki/输入界面与本地化.md#input)
