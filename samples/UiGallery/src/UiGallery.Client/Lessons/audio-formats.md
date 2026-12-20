## 导入时选对资源类型

点「播放音乐」，把总音量调到 50%，曲目音量调到 60%。两者相乘得到 30% 的增益。再把任意一项拉到 0，听一听变化。离开这一课后恢复原来的总音量。

<!-- preview -->

短音效用 `wind.sound`，长音乐用 `wind.music`。短声可以用 WAV 或 Ogg Vorbis。音乐还可以用 MP3，Tracker 格式需要手动加 `WindEngine.Audio.Tracker` 并注册解码器。选择资源格式后先在目标宿主播放一次，确认声明、解码器和音频设备都已启用。

在创建应用之前，用 `MusicDecoderRegistry.CreateDefault()` 取得带基础格式的注册表，按需调用 `TrackerMusicDecoder.RegisterAll(registry)`，再把注册表传给支持它的宿主。`wind.music` 仍然走同一套播放接口。接入示例见 [Tracker 包说明](../../../../../src/audio/WindEngine.Audio.Tracker/README.md)。

## 在游戏中控制混音

用 `Audio.SoundVolume` 控制全局音效，`Audio.MusicVolume` 控制全局音乐。单曲可单独设 `MusicTrack.SetVolume`，单个声音实例可设音量与声像。更新实例前看它是否还在播放，用完及时释放。立体声 UI 音效适合固定播放。场景声可用单声道加 `Apply3D`。

例如音乐总音量为 0.5，当前曲目音量为 0.6，两者相乘得到 0.3。让设置页滑块只控制总音量，转场淡出只改曲目音量，恢复播放时就不会丢失玩家偏好。排查无声时先分开检查这两处，再看 `IsPaused` 与输出设备。

切入后台时，宿主可能暂停音频。浏览器通常要等用户操作。把播放按钮和音量设置放到界面，回来后以真实播放器状态为准。

## 麦克风

麦克风是宿主能力。先配置目标平台要求的权限说明，再从录音按钮调用 `Microphone.StartAsync()`，由宿主处理设备打开和权限请求。按 `SampleRate` 读 PCM16 样本，离开页面时停止。没有可用设备、拒绝权限或页面失活时，录音界面要显示实际状态。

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

样本是单声道有符号 PCM16。先转成 `int` 再求绝对值，可以表示最小样本 −32768 的幅度。若采样率为 48,000，每次读到 960 个样本就相当于 20 毫秒。一次 `Read` 返回 0 表示这次没有读到数据，下一次更新还可以继续读。

录音启动还在等待时禁用重复点击。应用失活会中断录音或正在打开的会话，恢复后更新按钮状态，让玩家决定是否再录。保存音频时用 `SampleRate` 写采样率。关掉录音页后调用 `Stop()`。请求权限失败时保留录音按钮，并在旁边显示原因。

[音频试听](audio) · [音频与视频文档](../../../../../docs/wiki/音频与视频.md)
