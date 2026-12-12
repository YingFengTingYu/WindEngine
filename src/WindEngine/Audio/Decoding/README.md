# 托管音乐播放

核心内置 WAV、Ogg Vorbis、MP3 解码和播放。音乐由 ResourceManager 的 `wind.music` 资源加载，曲目及其数据通过租约管理，运行时不从磁盘路径读取。

宿主提供 IAudioDevice，Application 持有 AudioService。MusicDecoderRegistry 保存显式注册的解码器，默认不含 tracker 格式；需要时引用 WindEngine.Audio.Tracker 并调用 TrackerMusicDecoder.RegisterAll(registry)，再把注册器传给宿主。

曲目释放时停止该曲目的播放并释放解码器；Application 退出继续完成音频和设备的清理，即使某个资源卸载失败。
