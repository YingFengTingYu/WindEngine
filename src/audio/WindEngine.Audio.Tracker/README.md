# WindEngine.Audio.Tracker

可选的托管 tracker 播放包，多个文件格式共用同一套演奏和 PCM 输出，不使用原生 OpenMPT 库。游戏的音乐资源仍声明为 `wind.music`。把注册表交给平台宿主：

```csharp
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Tracker;

MusicDecoderRegistry registry = MusicDecoderRegistry.CreateDefault();
TrackerMusicDecoder.RegisterAll(registry);
```

也可以只注册需要的格式，例如 `registry.Register(new TrackerMusicDecoder("xm"))`。

| 后缀 | 读取范围 | 已知边界 |
| --- | --- | --- |
| `.mo3` | 沿用原有容器、采样和播放路径 | 原有解码器的版本及采样限制不变 |
| `.xm` | FastTracker II 1.02–1.04、采样差分 PCM、音量列和常规包络 | 不支持 OXM、ADPCM、扩展长 pattern 或 OpenMPT 私有扩展 |
| `.it` | IT 2.x 采样/乐器模式、压缩采样 IT214/215、包络与 sustain 循环 | 不支持 IT 1.x 乐器、MPTM、外置采样与非 IT PCM 扩展 |
| `.mod` | 常见带签名的 31 采样 MOD，单声道有符号 PCM、有限音高表和循环 | 不把无签名 15 采样、StarTrekker 等变体当通用 MOD |
| `.s3m` | 常规 PCM（8/16 位、单/双声道）和旋律 OPL 乐器 | 不支持 OPL 节奏乐器及未实现的打包方式 |
| `.mtm` | MultiTracker 轨道及 pattern、8/16 位无符号 PCM、循环 | 不保证所有历史播放器的速度/节拍差异完全一致 |

用 OpenMPT 作格式行为与音频测试参考，见 [OpenMPT soundlib](https://github.com/OpenMPT/openmpt/tree/11363ff11ba021b1cf1533da17d9fdf20c8d883c/soundlib)。仓库的六个小型合成测试素材用于验证 `wind.music` 打包、解码、混音与卸载，不等于已验证所有真实曲目或与 OpenMPT 全量兼容。

## 一份乐谱，多个播放实例

需要用不同声部演奏同一首曲子时，只加载一次 `wind.music`。调用 `MusicTrack.CreateLayer()` 得到同一混音器上的独立音轨。新音轨初始为停止状态，不会复制原音轨当前的播放位置或音量。通过 `CanCreateLayer` 判断其他解码器是否支持这项能力。

```csharp
using WindEngine.Audio.Playback;
using WindEngine.Resources;

using var lease = resources.Get<MusicTrack>(new ResourceId("game", "theme")).Load();
MusicTrack main = lease.Value;
using var drums = main.CreateLayer();
main.Play();
drums.Play();
main.SetTrackerChannelVolume(0, 0);
drums.SetTrackerChannelVolume(1, 0);
main.TrySeek(TimeSpan.Zero, drums);
```

原音轨归资源租约管理。调用者负责释放额外创建的音轨，原租约结束后这些音轨仍能播放。释放最后一个播放实例并放下模块引用后，共享的采样和乐谱即可回收。引擎不会按路径全局缓存曲目。

自管混音的宿主可以直接复用解析结果。六种格式都能通过 `Decode` 生成 `Mo3Module`，再创建标准的 `MusicPlayback`。已有 `Mo3Module.Load` 结果也能直接传给 `CreatePlayback`。

```csharp
var decoder = new TrackerMusicDecoder("mo3");
var module = decoder.Decode(bytes);
using MusicPlayback melody = TrackerMusicDecoder.CreatePlayback(module, () => 1.0, 48000);
using MusicPlayback rhythm = TrackerMusicDecoder.CreatePlayback(module, () => 1.0, 48000);
melody.Play();
rhythm.Play();
((ITrackerPlayback)rhythm).SetMusicBpm(155);
```

每个实例有独立的播放位置、节奏、增益、静音和效果状态，修改采样的 MOD 效果使用实例私有副本。创建和解析放在音频回调之外，宿主负责将每个实例的控制操作与混音串行化。
