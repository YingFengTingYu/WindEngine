## 播放音效和音乐

预览中可以试听一声合成提示音和一段循环旋律。左右两个按钮分别设置声像。把音量滑到 0，再拉回来，能直接听到变化。浏览器和部分宿主需要先收到点击或触摸，才会启用音频设备。

<!-- preview -->

在资源清单里把短声声明成 `wind.sound`，背景音乐声明成 `wind.music`。这两种基础类型随核心包提供。先检查 `Application.Audio` 是否可用。宿主没有启用音频时，可以把试听按钮禁用并保留无声玩法。

## 让名字和资源类型对上

打开 [媒体清单](../../../assets/media/media.pack.json)。若想在 Beacon 里复现，把 `chime.wav` 和 `theme.wav` 放到 `assets` 下，再把以下两条记录并入现有清单的 `resources` 数组。

```json
{ "id": "Chime", "group": "audio", "type": "wind.sound", "source": "chime.wav" },
{ "id": "Theme", "group": "audio", "type": "wind.music", "source": "theme.wav" }
```

重新构建，挂载目录后创建 `var assets = new BeaconResources(Resources);`。`SoundClip` 是短声音素材，`SoundInstance` 是一次播放所用的控制对象。`MusicTrack` 自身提供暂停、恢复和跳转。播放类型位于 `WindEngine.Audio.Playback`。

常用短音效保留一个 `CreateReusableInstance()` 返回的实例。每次 `Play(false)` 从头播放，返回值会告诉你是否拿到了通道。音乐用 `MusicTrack.Play`、`Pause`、`Resume` 和 `Stop` 控制。场景退出前先释放短音效实例，再释放素材租约。

<!-- code -->

`CreateReusableInstance()` 暂时不占用通道。播放失败可以稍后重试。对同一个实例再次调用 `Play` 会从头开始。希望两声提示叠在一起时，要为它们分别准备实例。音乐从暂停处继续用 `Resume()`，再次调用 `Play()` 会从开头开始。

单声道音效可以用 `Apply3D(listener, emitter)` 更新位置、速度与参考距离。Tracker 格式需要手动引用 `WindEngine.Audio.Tracker`，把解码器注册到宿主使用的 `MusicDecoderRegistry`。普通 WAV、Vorbis 和 MP3 音乐用主包的解码器。

## 调音量、声像和进度

短音效实例的声像范围是 −10000 到 10000，0 是居中。音量用 0–1。`AdjustPitch` 按半音改音高。`CreateInstance()` 会立即预留一个通道，通道满时返回 `null`。一次性声音可以在取得实例后调用 `Play(false, autoRelease: true)`，自然播完会自动释放。若中途显式 `Stop()`，自动释放会取消，仍要自行释放实例。

下面假设 `voice` 已创建，`music` 是 `theme.Value`。示例中的跳转只在玩家请求时执行一次。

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

想听到声源由近及远的变化，进入[空间音效实验](audio-spatial)，用滑块移动声源。

[格式、空间音频和麦克风](../../../../../docs/wiki/音频与视频.md)
