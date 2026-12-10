using System;

namespace WindEngine
{
    [Flags]
    public enum ImageDataLocation
    {
        None = 0,
        Cpu = 1,
        Gpu = 2,
        CpuAndGpu = Cpu | Gpu
    }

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

    public interface IGraphicsDriver : IDisposable
    {
        RenderContext Context => RenderDevice.Context;

        RenderDevice RenderDevice { get; }

        /// <summary>The optional compute device, or null when this driver has no compute support.</summary>
        ComputeDevice ComputeDevice => null;

        object NativeSpriteBatch { get; }

        object NativeGraphicsDevice { get; }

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

        DeviceImage CreateImage(int width, int height);
        DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format);
        int MaxColorTargets => 1;
        DeviceImage CreateRenderTarget(int width, int height);
        Image CreateImage(Image parent, int s, int t, int width, int height);
        DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height);
        DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget);
        DeviceImage CreateImageCopy(Image image);
        void GetImageData(Image image, int[] data);
        ValueTask GetImageDataAsync(Image image, int[] data)
        {
            GetImageData(image, data);
            return ValueTask.CompletedTask;
        }
        void SetImageData(Image image, int[] data);
        void SetImageData(Image image, Rect? destination, Array data);
        void SetPreferredBackBufferSize(int width, int height);
        void SetFullScreen(bool isFullScreen);
        void SetHardwareModeSwitch(bool hardwareModeSwitch);
        void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations);
        void ApplyScreenChanges();
        void ToggleFullScreen();
        void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform);
        void EndFrame();
        void SetupPrimitiveMatrices();
        void SetupPrimitiveMatrices(int width, int height);
        void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch);
    }
}
