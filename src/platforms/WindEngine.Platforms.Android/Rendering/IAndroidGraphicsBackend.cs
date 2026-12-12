using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Android
{
    public interface IAndroidGraphicsBackend : IDisposable
    {
        string Name { get; }

        IGraphicsDriver GraphicsDriver { get; }

        bool HasSurface { get; }

        void AttachWindowSurface(nint nativeWindow);
        void DestroySurface();
        void MakeCurrent();
        void OnDrawableSizeChanged();
        void Flush();
        void SwapBuffers();
        void PresentBootstrapFrame();
    }
}
