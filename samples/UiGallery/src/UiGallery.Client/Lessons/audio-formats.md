## 导入时选对资源类型

短音效用 `wind.sound`，长音乐用 `wind.music`。短声可以用 WAV 或 Ogg Vorbis。音乐还可以用 MP3，Tracker 格式需要手动加 `WindEngine.Audio.Tracker` 并注册解码器。选择资源格式后先在目标宿主播放一次，确认声明、解码器和音频设备都已启用。

## 在游戏中控制混音

用 `Audio.SoundVolume` 控制全局音效，`Audio.MusicVolume` 控制全局音乐。单曲可单独设 `MusicTrack.SetVolume`，单个声音实例可设音量与声像。更新实例前看它是否还在播放，用完及时释放。立体声 UI 音效适合固定播放；场景声可用单声道加 `Apply3D`。

切入后台时，宿主可能暂停音频。浏览器通常要等用户操作。把播放按钮和音量设置放到界面，回来后以真实播放器状态为准。

## 麦克风

麦克风是宿主能力。先从按钮等主动操作请求权限，再 `Microphone.StartAsync()`。按 `SampleRate` 读 PCM16 样本，离开页面时停止。没有可用设备、拒绝权限或页面失活时，录音界面要显示实际状态。

### 读一批样本显示输入电平

从录音按钮里调用 `StartAsync`。更新时重复使用同一块缓冲区。`Read` 返回这次实际拿到的样本数，只读那一段。

```csharp
if (Microphone.IsSupported)
    await Microphone.StartAsync();

// OnUpdate，buffer 是提前分配的 short[]。
int read = Microphone.Read(buffer);
int peak = 0;
for (int i = 0; i < read; i++)
    peak = Math.Max(peak, Math.Abs((int)buffer[i]));
meter.Value = peak / 32768f;
```

保存音频时用 `SampleRate` 写采样率。关掉录音页后调用 `Stop()`。请求权限失败时保留录音按钮，并在旁边显示原因。

[音频试听](audio) · [音频与视频文档](../../../../../docs/wiki/音频与视频.md)
