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
