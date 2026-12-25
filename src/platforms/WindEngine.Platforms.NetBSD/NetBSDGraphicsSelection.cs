using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.NetBSD;

internal static class NetBSDGraphicsSelection
{
    private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES, GraphicsBackend.Vulkan];

    internal static T Create<T>(GraphicsBackend requested, string saved, Func<GraphicsBackend, T> start, out GraphicsBackend active)
        => GraphicsBackendSelection.Create(requested, saved, DefaultOrder, start, out active, "NetBSD");
}
