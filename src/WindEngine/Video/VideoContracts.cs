using WindEngine.Graphics.Imaging;
using System;

namespace WindEngine
{
    public readonly record struct VideoDisplayArea(double X, double Y, double Width, double Height, bool IsVisible)
    {
        public static VideoDisplayArea Hidden { get; } = new(0.0, 0.0, 0.0, 0.0, false);
    }

    public enum VideoPlaybackState
    {
        Preparing,
        Ready,
        Playing,
        Paused,
        Ended,
        Failed,
        Disposed
    }

    public interface IVideoPlayer : IDisposable
    {
        VideoPlaybackState State { get; }

        /// <summary>Current engine texture, when the backend renders through the engine.</summary>
        Image Frame => null;

        int Width { get; }

        int Height { get; }

        TimeSpan Duration { get; }

        TimeSpan Position { get; }

        bool IsLooping { get; set; }

        double Volume { get; set; }

        string Error { get; }

        void Play();
        void Pause();
        void Stop();
        void Seek(TimeSpan position);
        void SetDisplayArea(VideoDisplayArea area);
        void Update();
    }

    public interface IVideoPlayerFactory
    {
        bool IsSupported { get; }

        IVideoPlayer Open(string source);
    }

    internal sealed class UnsupportedVideoPlayerFactory : IVideoPlayerFactory
    {
        public static UnsupportedVideoPlayerFactory Instance { get; } = new();

        private UnsupportedVideoPlayerFactory()
        {
        }

        public bool IsSupported => false;

        public IVideoPlayer Open(string source)
        {
            throw new PlatformNotSupportedException("Video playback is not available on this platform.");
        }
    }
}
