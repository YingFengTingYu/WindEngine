#if !ILBACKPORT_WP7
using System.ComponentModel;
using System.Runtime.InteropServices;
using WindEngine.App.Storage;

namespace WindEngine.Graphics.Rendering
{
    // Hosts supply the registered order. Only device construction belongs inside the retry boundary.
    internal static class GraphicsBackendSelection
    {
        internal static bool IsUnavailable(Exception error) =>
            error is NotSupportedException or DllNotFoundException or EntryPointNotFoundException
                or GraphicsDeviceException or Win32Exception or COMException;

#if !ILBACKPORT
        internal static T Create<T>(GraphicsBackend requested, IRegistry? registry, IReadOnlyList<GraphicsBackend> order,
            Func<GraphicsBackend, T> start)
        {
            string? saved = requested == GraphicsBackend.Auto ? registry?.GetString("graphics.backend") : null;
            return Create(requested, saved, order, start, out _);
        }

        internal static T Create<T>(GraphicsBackend requested, string? saved, IReadOnlyList<GraphicsBackend> order,
            Func<GraphicsBackend, T> start, out GraphicsBackend active, string? platform = null)
        {
            active = requested;
            if (requested != GraphicsBackend.Auto)
            {
                if (!order.Contains(requested))
                {
                    throw new NotSupportedException($"Graphics backend {requested} is not registered.");
                }

                return Start(requested);
            }

            // Enum.TryParse also accepts comma-separated combinations for non-flags enums.
            GraphicsBackend preferred = GraphicsBackend.Auto;
            if (saved != null && !saved.Contains(',') && Enum.TryParse(saved, true, out GraphicsBackend parsed)
                && order.Contains(parsed))
            {
                preferred = parsed;
            }

            List<Exception> failures = new();
            foreach (GraphicsBackend candidate in Candidates())
            {
                try
                {
                    T result = Start(candidate);
                    active = candidate;
                    return result;
                }
                catch (Exception error) when (IsUnavailable(error))
                {
                    failures.Add(new InvalidOperationException($"{candidate} initialization failed.", error));
                }
            }

            AggregateException failure = new("No registered graphics backend could create a device.", failures);
            if (platform != null)
            {
                throw new PlatformNotSupportedException($"No native {platform} graphics backend could be initialized.", failure);
            }

            throw failure;

            T Start(GraphicsBackend backend) => start(backend)
                ?? throw new InvalidOperationException($"Graphics factory {backend} returned null.");

            IEnumerable<GraphicsBackend> Candidates()
            {
                if (preferred != GraphicsBackend.Auto)
                {
                    yield return preferred;
                }

                foreach (GraphicsBackend backend in order)
                {
                    if (backend != preferred)
                    {
                        yield return backend;
                    }
                }
            }
        }
#endif
    }
}
#endif
