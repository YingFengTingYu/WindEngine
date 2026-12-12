## 每段代码放在哪

1. 在 `OnInitialize` 注册加载器、创建 UI、订阅输入。小资源可以直接加载，大场景用异步加载。
2. 在 `OnUpdate(TimeSpan elapsed)` 移动角色、推进动画、扣掉冷却时间。用 `elapsed.TotalSeconds` 换算速度。
3. 在 `OnDraw(DrawingContext g, double interpolation)` 画场景。上一逻辑步和当前步之间可以做插值，UI 会在场景之后绘制。
4. 在 `OnDispose` 解除订阅，先释放场景对象，再释放它用的资源租约。

默认每秒更新 60 次。低帧率时一次绘制前可能连续跑几次更新。把「开火」这样的按下事件记在队列里，取出一次就删掉。持续移动可以读取方向键的当前状态。

## 窗口拉伸后

`OnResize` 有可能在初始化前调用。布局和重建离屏目标前，检查相关对象已经创建。可见逻辑范围看 `Viewport.LogicalBounds`，实际渲染像素看 `Render.FrameRenderSize`。有刘海和系统手势条的页面，在 `UiSafeAreaNode` 里放按钮。

如果角色在切回游戏时还在走，接住 `InputEventKind.Reset`，并在 `OnActiveChanged(false)` 清掉长按和拖动状态。

[用方块试一下固定步长](start-2d) · [应用 与异步工作](../../../../../docs/应用循环.md)
