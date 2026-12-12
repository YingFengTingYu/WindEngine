## 装入播放器

先把影片以 `wind.video` 登记到资源清单。Gallery 使用独立的媒体目录和视频 bundle。自己的项目需要手动引用 `WindEngine.Video.Managed` 并设置 `Videos.Backend = new ManagedVideoBackend()`，资源构建则用项目现有的 `WindEngine.Build` 配置。

`Videos.Open(reference)` 得到 `VideoPlayer`，调用 `Play`、`Pause`、`Seek` 和 `Stop` 控制播放，用 `Position`、`Duration` 和 `State` 刷新状态显示。`IsLooping` 控制播完后是否从头开始。网页预览先显示「正在加载视频…」，由网页宿主按需下载并保留视频 bundle，再打开播放器并自动开始播放。预览素材无声，便于看暂停和跳转。

<!-- preview -->

把播放器交给 `UiVideoNode` 时，可以让节点持有并在卸载时释放。想把帧绘进 2D 场景或其他渲染目标时，可读 `Frame` 并用 `DrawingContext.DrawImage` 绘制；解码完前帧可能为空。自己持有播放器则在退出场景时释放它。

先在目标设备检查所用的编码、分辨率和音轨。大影片优先放独立 bundle，保留原片和导入设置，方便换平台时重编码。

## 给播放器接上进度条

`Seek` 接受 `TimeSpan`，所以进度条可以使用 0–1 的范围。用户拖动时提交新的时间，每帧更新显示时关闭回调，避免程序自己更新滑块又触发一次跳转。

```csharp
progress.ValueChanged = (_, value) =>
    player.Seek(TimeSpan.FromSeconds(player.Duration.TotalSeconds * value));

// OnUpdate
double total = player.Duration.TotalSeconds;
if (total > 0)
    progress.SetValue(player.Position.TotalSeconds / total, false);
```

`State` 为 `Failed` 时用 `Error` 显示原因，`Frame` 为空时可以保留占位图。把同一个播放器交给两个节点时，只让一方负责释放。静音可用 `Volume = 0`，播完后需要从头来则设 `IsLooping`。

[UI 图像与视频](media) · [音频与视频文档](../../../../../docs/wiki/音频与视频.md)
