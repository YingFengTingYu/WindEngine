using WindEngine.Graphics.Imaging;
using System;

namespace WindEngine.Graphics.Rendering
{
    public enum RenderSortMode
    {
        Deferred,
        Immediate
    }

    public enum RenderRasterizerMode
    {
        Default,
        Scissor
    }

    [Flags]
    public enum RenderDisplayOrientation
    {
        Default = 0,
        LandscapeLeft = 1,
        LandscapeRight = 2,
        Portrait = 4,
        PortraitDown = 8
    }

    /// <summary>Transfers use physical texels in top-down row order. Packed integers are ABGR.</summary>
    public interface IImageTransfers
    {
        DeviceImage CreateImage(int width, int height);
        DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format);
        int MaxColorTargets => 1;
        DeviceImage CreateRenderTarget(int width, int height);
        ImageView CreateImage(Image parent, int s, int t, int width, int height);
        DeviceImage CreateImageCopy(Image image);
        void GetImageData(Image image, int[] data);
        ValueTask GetImageDataAsync(Image image, int[] data)
        {
            GetImageData(image, data);
            return BclCompat.CompletedValueTask;
        }
        void SetImageData(Image image, int[] data);
        void SetImageData(Image image, Rect? destination, Array data);
    }

    public interface IFrameSubmission
    {
        void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform);
        void FlushDraws();
        void EndFrame();
    }

    public interface IGraphicsDriver : IDisposable, IImageTransfers, IFrameSubmission
    {
        RenderContext Context => RenderDevice.Context;

        RenderDevice RenderDevice { get; }

        /// <summary>The optional compute device, or null when this driver has no compute support.</summary>
#nullable enable annotations
        ComputeDevice? ComputeDevice => null;
#nullable restore annotations

        int BackBufferWidth { get; }

        int BackBufferHeight { get; }

        int DisplayWidth { get; }

        int DisplayHeight { get; }

        /// <summary>Whether the host accepts requests to enter and leave fullscreen.</summary>
        bool CanToggleFullScreen => false;
        bool IsFullScreen { get; }

        int PreferredBackBufferWidth { get; }

        int PreferredBackBufferHeight { get; }

        int ViewportWidth { get; }

        int ViewportHeight { get; }

        bool SupportsRenderEffects { get; }

        void SetPreferredBackBufferSize(int width, int height);
        void SetFullScreen(bool isFullScreen);
        void SetHardwareModeSwitch(bool hardwareModeSwitch);
        void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations);
        void ApplyScreenChanges();
        void ToggleFullScreen();
    }
}
