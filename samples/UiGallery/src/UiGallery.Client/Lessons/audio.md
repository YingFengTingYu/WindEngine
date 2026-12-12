## 播放音效和音乐

下面可以试听一声合成提示音和一段循环旋律。左右两个按钮分别设置声像。把音量滑到 0，再拉回来，能直接听到变化。浏览器和部分宿主需要先收到点击或触摸，才会启用音频设备。

<!-- preview -->

在资源清单里把短声声明成 `wind.sound`，背景音乐声明成 `wind.music`。这两种基础类型随核心包提供。宿主需要启用音频，App 中有 `AudioService` 才能加载这两类资源。

常用短音效保留一个 `CreateReusableInstance()` 返回的实例。每次 `Play(false)` 从头播放，返回值会告诉你是否拿到了通道。音乐用 `MusicTrack.Play`、`Pause`、`Resume` 和 `Stop` 控制。场景退出前先释放短音效实例，再释放素材租约。

<!-- code -->

单声道音效可以用 `Apply3D(listener, emitter)` 更新位置、速度与参考距离。Tracker 格式需要手动引用 `WindEngine.Audio.Tracker`，把解码器注册到宿主使用的 `MusicDecoderRegistry`。普通 WAV、Vorbis 和 MP3 音乐用主包的解码器。

## 调音量、声像和进度

短音效实例的声像范围是 −10000 到 10000，0 是居中。音量用 0–1；`AdjustPitch` 按半音改音高。一次性声音可以用 `CreateInstance()` 配合 `Play(false, autoRelease: true)`，没有播放成功时记得释放实例。按钮音这类会反复用到的声音可以一直持有一个可复用实例。

```csharp
// 例如命中左侧目标时，让声音偏左并升两个半音。
voice.SetVolume(.65);
voice.SetPan(-4000);
voice.AdjustPitch(2);
voice.Play(looping: false);

// 时间轴可拖动时再尝试跳转。
if (music.CanSeek && music.TrySeek(TimeSpan.FromSeconds(15)))
    seekLabel.Text = music.Position.ToString(@"mm\:ss");
```

暂停用 `Pause()`，继续用 `Resume()`。需要逐步淡出时用 `FadeOut`，传每次混音更新的音量降幅。更新进度条时同时检查 `IsPlaying`、`IsPaused` 与 `Duration`，避免把无法跳转的音乐当成可拖动的进度条。

[格式、空间音频和麦克风](../../../../../docs/wiki/音频与视频.md)
