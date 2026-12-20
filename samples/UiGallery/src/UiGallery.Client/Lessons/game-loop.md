## 谁驱动这一帧

拖动滑块，把一帧耗时从 10 毫秒调到 40 毫秒。绿色方块表示完成的逻辑步，橙色表示剩余时间。每次调整都从空的 `FrameScheduler` 开始，拖到最右侧还能看到超出更新上限的时间。

<!-- preview -->

`host.Run` 把平台事件和经过的时间送给 `WindEngine.App.Application`。在游戏类中覆写回调即可。读 [FirstGame.cs](../../../starter/src/Beacon.Client/FirstGame.cs) 时，按下表找每份状态从哪里来、何时失效。

| 回调 | 适合放在这里的工作 | 需要留意 |
| --- | --- | --- |
| `OnInitialize()` | 挂载资源目录，创建字体和 UI，订阅输入 | 只做一次。需要配对释放的对象在这里创建 |
| `OnUpdate(TimeSpan elapsed)` | 消费操作、推进模拟与动画 | 每次推进一个逻辑步，速度乘 `elapsed.TotalSeconds` |
| `OnDraw(DrawingContext graphics, double interpolation)` | 清背景，画插值后的位置 | 这一帧结束后由引擎接着绘制 UI，画布由引擎管理 |
| `OnActiveChanged(bool active)` | 失活时清除长按和拖动，恢复时决定是否继续 | 默认失活时仍可处理应用队列，系统挂起期间无法保证执行 |
| `OnDispose()` | 解除输入订阅，移除节点，按依赖逆序释放对象 | 初始化中途失败也可能进入，检查对象是否已创建 |

## 为什么绘制前可能更新两次

默认逻辑步长约 16.67 毫秒。假设刚好没有余量，下一帧用时 40 毫秒。调度器先执行两次更新，还剩约 6.67 毫秒，传给绘制的 `interpolation` 约为 0.4。若随后只过了 5 毫秒，累计时间还不够一步，可以直接再画一次。

```csharp
// OnUpdate
previous = position;
position = PlayerMotion.Move(position, direction, elapsed.TotalSeconds);

// OnDraw
double visible = previous + (position - previous) * interpolation;
```

插值只用于显示。把 `visible` 写回模拟会改变下一步的起点。角色复位时可以同时设 `previous = position = .5`，避免从旧位置滑回来。按住移动键时每步都读取方向，确认操作只消费一次，详见[输入路由](input-routing)。

`Frames.Step` 和 `Frames.DroppedTime` 可以帮助定位卡顿。默认每帧最多追 8 步，超出预算的整步积压会被丢弃。若在构造时用 `FrameScheduleOptions` 关闭固定步长，每帧用限幅后的时间更新一次，直接显示当前状态即可。

## 让窗口变宽，观察画面边缘

在 `FirstGame.cs` 文件顶部加 `using WindEngine.Display;`，在类内加入以下覆写。保持原来的 960 × 540 设计尺寸，先拉宽再拉高窗口。

```csharp
protected override ScreenScaleOptions ChooseScreenScale(int drawableWidth, int drawableHeight)
    => new(ScreenScaleMode.Fit, 960, 540);
```

- `Fit` 保留完整设计画面，多余的空间留边。指针落在边上时，`InputEvent.IsInsideViewport` 为假。
- 改成 `Expand` 后，宽屏上会看见更多横向区域，`Viewport.LogicalBounds.X` 可能为负。`FirstGame.Draw` 从传入的左上角开始填背景，因而能覆盖这部分。
- `Cover` 铺满窗口并裁掉一部分画面。`Stretch` 分开缩放两个轴，圆可能变成椭圆。对照 [Gallery 的固定缩放策略](../GalleryApp.cs) 还可以试 `Fixed`。

`Viewport` 是这次窗口映射的只读快照。画整像素矩形时取 `EnclosingLogicalBounds`，检查窗口像素看 `PixelWidth` 和 `PixelHeight`，检查整帧实际渲染分辨率看 `Render.FrameRenderSize`。离屏预览有自己的尺寸。

首次 `OnResize` 可能早于 `OnInitialize`。按最新尺寸排版前，先确认节点已经创建。只有遮挡边缘发生变化时还需关注 `OnSafeAreaChanged`。普通顶栏和底栏交给 [UiSafeAreaNode](layout) 即可。

[动手调整视口](viewport) · [异步任务](async) · [应用循环详解](../../../../../docs/应用循环.md)
