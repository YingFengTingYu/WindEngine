using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.Linux;

internal static class LinuxGraphicsSelection
{
    private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.OpenGLES, GraphicsBackend.OpenGL, GraphicsBackend.Vulkan];

    internal static T Create<T>(GraphicsBackend requested, string saved, Func<GraphicsBackend, T> start, out GraphicsBackend active)
        => GraphicsBackendSelection.Create(requested, saved, DefaultOrder, start, out active, "Linux");
}
