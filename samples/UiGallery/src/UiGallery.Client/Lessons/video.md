## 装入播放器

先把影片以 `wind.video` 登记到资源清单。Gallery 使用独立的媒体目录和视频 bundle。自己的项目需要手动引用 `WindEngine.Video.Managed` 并设置 `Videos.Backend = new ManagedVideoBackend()`，资源构建则用项目现有的 `WindEngine.Build` 配置。

`VideoClip` 和 `VideoPlayer` 在 `WindEngine.Video` 中，`ManagedVideoBackend` 在 `WindEngine.Video.Managed` 中。这条解码路径可以先用 H.264 8 位 SDR 画面和可选的 AAC 音轨验证。MP4 是容器，同样的扩展名可能装有不同编码。

`Videos.Open(reference)` 得到 `VideoPlayer`，调用 `Play`、`Pause`、`Seek` 和 `Stop` 控制播放，用 `Position`、`Duration` 和 `State` 刷新状态显示。`IsLooping` 控制播完后是否从头开始。网页预览先显示「正在加载视频…」，由网页宿主按需下载并保留视频 bundle，再打开播放器并自动开始播放。预览素材无声，便于看暂停和跳转。

<!-- preview -->

## 从就绪到第一帧

下面假设 `clip` 是已挂载目录中的 `ResourceRef<VideoClip>`，`page` 是当前页容器。在应用线程执行。播放器内部会取得并持有租约，视频服务按呈现帧推进播放。

```csharp
Videos.Backend ??= new ManagedVideoBackend();
var node = page.Add(new UiVideoNode
{
    Layout = UiLayoutSpec.Size(320, 180),
    AutoPlay = false
});
var player = Videos.Open(clip);
node.Player = player;
player.IsLooping = true;
player.Play();
```

把播放器交给 `UiVideoNode` 时，可以让节点持有并在卸载时释放。想把帧绘进 2D 场景或其他渲染目标时，可读 `Frame` 并用 `DrawingContext.DrawImage` 绘制。解码完前帧可能为空。自己持有播放器则在退出场景时释放它。

`Frame` 是借用的图像，纹理可能被下一帧复用，调用方无需释放。音轨可用时，托管后端按设备实际取走的 PCM 帧推进同步。无声预览按呈现帧时间前进。让进度条读取 `Position`，可以避免用逻辑更新时间自行累加造成的漂移。

先在目标设备检查所用的编码、分辨率和音轨。大影片优先放独立 bundle，保留原片和导入设置，方便换平台时重编码。

## 给播放器接上进度条

`Seek` 接受 `TimeSpan`，所以进度条可以使用 0–1 的范围。用户拖动时提交新的时间，每帧更新显示时关闭回调，避免程序自己更新滑块又触发一次跳转。

```csharp
progress.ValueChanged = (_, value) =>
{
    if (player.Duration > TimeSpan.Zero)
        player.Seek(TimeSpan.FromSeconds(player.Duration.TotalSeconds * value));
};

// OnUpdate
double total = player.Duration.TotalSeconds;
if (total > 0)
    progress.SetValue(player.Position.TotalSeconds / total, false);
```

按暂停后再点「回到开头」，位置应回到零并保持暂停。`Stop()` 会暂停并回到零。`State` 为 `Failed` 时用 `Error` 显示原因并重新打开播放器，`Frame` 为空时可以保留占位图。把同一个播放器交给两个节点时，只让一方负责释放。静音可用 `Volume = 0`，播完后需要从头来则设 `IsLooping`。

[UI 图像与视频](media) · [音频与视频文档](../../../../../docs/wiki/音频与视频.md)
