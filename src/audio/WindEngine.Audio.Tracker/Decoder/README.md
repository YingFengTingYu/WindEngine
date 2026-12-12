# 可选 MO3 解码与播放

此目录属于 WindEngine.Audio.Tracker，包含 MO3 容器、采样解码与内部 tracker 播放实现。基础引擎不依赖该模块。它使用 OpenMPT 移植算法和 Opal；NLayer 与 Vorbis 由核心提供。来源与许可见仓库 licenses/components/Mo3。

通过 MusicDecoderRegistry.CreateDefault() 创建注册器，再调用 Register(new TrackerMusicDecoder("mo3"))，并将注册器传给宿主。业务仍使用 ResourceManager 的 wind.music 资源和资源 ID，格式由资源的 extension 属性指定为 .mo3。无需文件路径，也无需运行时反射注册。

原始 tracker 格式使用独立的加载器，支持范围见上级 README。MO3 的格式检查和不支持功能会返回具体错误。
