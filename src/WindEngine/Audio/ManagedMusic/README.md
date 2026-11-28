# 托管音乐播放

核心内置 WAV、OGG 解码和播放。音乐由 ResourceManager 的 `wind.music` 资源加载，曲目及其数据通过租约管理，运行时不从磁盘路径读取。

宿主提供 IAudioDevice，App 持有 AudioService。MusicDecoderRegistry 保存显式注册的解码器，默认不含 MO3；需要时引用 WindEngine.Mo3 并注册 Mo3MusicDecoder，再把注册器传给宿主。

曲目释放时停止该曲目的播放并释放解码器；App 退出继续完成音频和设备的清理，即使某个资源卸载失败。
