using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.OpenHarmony
{
    public interface IOpenHarmonyGraphicsBackend : IDisposable
    {
        IGraphicsDriver GraphicsDriver { get; }

        bool HasSurface { get; }

        void AttachWindowSurface(nint nativeWindow);
        void DestroySurface();
        void MakeCurrent();
        void OnDrawableSizeChanged();
        void Flush();
        void SwapBuffers();
    }
}
