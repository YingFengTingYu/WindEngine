#nullable enable annotations
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Video;

public readonly record struct VideoDisplayArea(double X, double Y, double Width, double Height, bool IsVisible)
{
    public static VideoDisplayArea Hidden { get; } = new(0, 0, 0, 0, false);
}

public enum VideoPlaybackState
{
    Ready,
    Playing,
    Paused,
    Ended,
    Failed,
    Disposed
}

/// <summary>The engine owns scheduling. Backends receive one Advance call per presentation tick.</summary>
public interface IVideoBackend
{
    IVideoPlayback Open(VideoClip clip, IGraphicsDriver graphics, IAudioDevice? audio);
}

public interface IVideoPlayback : IDisposable
{
    /// <summary>Borrowed until the next advance, seek or disposal. May be null before the first picture.</summary>
    Image? Frame { get; }
    int Width => Frame?.Width ?? 0;
    int Height => Frame?.Height ?? 0;
    TimeSpan Duration { get; }
    TimeSpan Position { get; }
    float Volume { get; set; }
    void SetPlaying(bool playing);
    void Seek(TimeSpan position);
    void SetDisplayArea(VideoDisplayArea area) { }
    /// <returns>True after the last picture and audio sample have finished.</returns>
    bool Advance(TimeSpan elapsed);
}
