## 加载完成时，玩家可能已经离开了

点「开始加载」，在进度条走完前取消，再重新加载。为方便试验，预览先模拟约两秒的等待，再调用贴图的 `LoadAsync`。完成后检查 `Loop.CheckAccess()` 是否为 `True`。

<!-- preview -->

打开[视频课](video)，在等待资源期间切回目录。若下载晚一步完成，旧任务不应该再更新新页面，也不能留下无人释放的资源。可以在 [LoadPreviewVideoAsync](../GalleryDemos.Modules.cs) 中查看一次完整处理。

## 先确定续体在哪个线程

从 `Application` 生命周期或输入回调发起的普通 `await` 会捕获应用循环的同步上下文。继续执行时可以更新节点。工作线程、外部回调或 `ConfigureAwait(false)` 之后没有这项保证。可以用 `Loop.CheckAccess()` 检查当前线程。

| 需求 | 做法 |
| --- | --- |
| 读取已有资源 | 在应用回调中 `await imageRef.LoadAsync(token)`，页面持有返回的租约 |
| 工作线程完成后更新画面，并知道结果 | `await Loop.InvokeAsync(callback, token)`，观察返回任务的异常和取消 |
| 只需排队执行一次 | `Loop.Post(callback)`，同线程也会排队。可丢弃的通知可用 `TryPost` |
| 等下一次逻辑更新 | 记录状态，在 `OnUpdate` 消费。`Task.Yield()` 只让出本次执行 |

## 给加载页一个明确的生命周期

下面假定 `ReadLevelAsync` 只读取普通关卡数据，`ShowLevel` 负责更新 UI。每次进入页面创建新的取消源，保存返回任务。读完数据后需要显式回到应用线程，因为这次读取使用了 `ConfigureAwait(false)`。

```csharp
async Task LoadLevelAsync(CancellationToken token)
{
    var level = await ReadLevelAsync(token).ConfigureAwait(false);
    await Loop.InvokeAsync(() =>
    {
        token.ThrowIfCancellationRequested();
        ShowLevel(level);
    }, token);
}
```

再给页面一个可等待的入口。`ShowError` 显示失败原因。这个方法从应用线程调用，因此普通 `await` 返回后可以直接更新页面。

```csharp
async Task OpenLevelAsync(CancellationToken pageClosed)
{
    using var scene = CancellationTokenSource.CreateLinkedTokenSource(
        Loop.Lifetime, pageClosed);
    try
    {
        await LoadLevelAsync(scene.Token);
    }
    catch (OperationCanceledException) when (scene.IsCancellationRequested)
    {
        // 页面关闭，忽略这次取消。
    }
    catch (IOException error)
    {
        if (!scene.IsCancellationRequested)
            ShowError(error.Message);
    }
}
```

页面控制器为每次进入创建 `CancellationTokenSource`，把它的 `Token` 传给 `OpenLevelAsync`，保存返回的任务。返回按钮或切页逻辑先调用 `Cancel()`，再等待这次任务结束并释放取消源。这样即使读取结束后立刻切页，排队中的 `ShowLevel` 也能看到取消信号。其他未处理的异常由等待任务的调用方观察。

## 退出之前把必须完成的事做完

取消 `InvokeAsync` 的等待不会替你停掉网络请求，底层 I/O 也要接收同一个令牌。若取得了[图片租约](resources)后才发现页面已关闭，立即释放它。切页后重复打开同一关卡，也要区分前后两次请求。

应用线程上调用 `Wait()` 或 `.Result` 可能堵住下一步需要的回调。要确保完成存档，先异步等待写入成功，再 `RequestExit()`。`OnDispose` 同步执行，无法保证关闭后还有机会运行异步收尾。

[游戏循环](game-loop) · [AppLoop 调度文档](../../../../../docs/应用循环.md)
