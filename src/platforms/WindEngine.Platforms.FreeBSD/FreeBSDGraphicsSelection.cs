using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.FreeBSD;

internal static class FreeBSDGraphicsSelection
{
    private static readonly GraphicsBackend[] DefaultOrder = [GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES, GraphicsBackend.Vulkan];

    internal static T Create<T>(GraphicsBackend requested, string saved, Func<GraphicsBackend, T> start, out GraphicsBackend active)
    {
        active = requested;
        if (requested != GraphicsBackend.Auto) return start(requested);
        List<Exception> failures = [];
        bool triedPreferred = Enum.TryParse(saved, ignoreCase: true, out GraphicsBackend preferred) && DefaultOrder.Contains(preferred);
        if (triedPreferred && TryStart(preferred, out var selected))
        {
            active = preferred;
            return selected;
        }
        foreach (var candidate in DefaultOrder)
        {
            if (triedPreferred && candidate == preferred) continue;
            if (TryStart(candidate, out selected))
            {
                active = candidate;
                return selected;
            }
        }
        throw new PlatformNotSupportedException("No native FreeBSD graphics backend could be initialized.", new AggregateException(failures));

        bool TryStart(GraphicsBackend candidate, out T result)
        {
            try { result = start(candidate); return true; }
            catch (Exception error) when (error is NotSupportedException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                failures.Add(new InvalidOperationException($"{candidate} initialization failed.", error));
                result = default;
                return false;
            }
        }
    }
}
