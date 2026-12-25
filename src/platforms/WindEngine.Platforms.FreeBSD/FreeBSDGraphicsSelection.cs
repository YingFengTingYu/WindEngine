using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.FreeBSD;

internal static class FreeBSDGraphicsSelection
{
    private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES];

    internal static T Create<T>(GraphicsBackend requested, string saved, Func<GraphicsBackend, T> start, out GraphicsBackend active)
        => GraphicsBackendSelection.Create(requested, saved, DefaultOrder, start, out active, "FreeBSD");
}
