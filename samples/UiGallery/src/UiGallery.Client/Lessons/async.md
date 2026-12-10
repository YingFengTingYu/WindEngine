## I/O 完成后再更新场景

从 App 回调开始的异步方法可以正常 `await`。资源读取、网络、解析和保存可以分阶段完成。在后台线程得到结果后，用 `Loop.InvokeAsync` 回到 App 线程，再修改 UI、资源状态或 GPU 对象。只需排队执行时可用 `Loop.Post`。

给页面创建取消令牌，并和 `Loop.Lifetime` 关联。退回菜单或关闭应用时取消没做完的加载。需要保证真正属于当前场景时，在应用结果之前检查取消状态或场景标识。

若 `await` 的下一步依赖 App 线程，`Wait()` 或 `.Result` 会占住这个线程。给加载页显示进度和失败信息，让游戏循环继续响应。异步拿到资源租约后，若用户已离开场景，释放收到的资源即可。

## 关掉加载页后停止接收结果

打开场景时用 `CreateLinkedTokenSource(Loop.Lifetime)` 创建令牌，离开场景时先取消，再释放令牌源。这里假设 `ReadLevelAsync` 是游戏自己的加载函数。`InvokeAsync` 可等待回到 App 线程并执行完回调，`TryPost` 适合发一个可以放弃的通知。

```csharp
async Task LoadLevelAsync(CancellationToken token)
{
    try
    {
        var level = await ReadLevelAsync(token).ConfigureAwait(false);
        await Loop.InvokeAsync(() => ShowLevel(level), token);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested)
    {
        // 已退出这个场景。
    }
}
```

让加载页持有这次任务并处理读取失败。已有 `ResourceRef<T>` 时直接用 `LoadAsync(token)`，拿到租约后仍要给页面安排释放时机。`Loop.CheckAccess()` 可以用于检查当前位置是否已经在 App 线程。

[游戏循环](game-loop) · [AppLoop 调度文档](../../../../../docs/应用循环.md)
