using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.OpenHarmony
{
    public sealed class OpenHarmonyGraphicsDrivers
    {
        private readonly Dictionary<GraphicsBackend, Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend>> factories = new();
        public OpenHarmonyGraphicsDrivers Register(GraphicsBackend backend, Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend> factory)
        {
            if (backend == GraphicsBackend.Auto)
            {
                throw new ArgumentException("Register a concrete backend.", nameof(backend));
            }

            this.factories.Add(backend, factory ?? throw new ArgumentNullException(nameof(factory)));
            return this;
        }

        public IOpenHarmonyGraphicsBackend Create(IGraphicsDriverHost host, nint window, GraphicsBackend requested)
        {
            if (requested != GraphicsBackend.Auto)
            {
                return this.factories.TryGetValue(requested, out Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend> factory) ? factory(host, window) : throw new NotSupportedException($"DrawingContext backend {requested} is not registered.");
            }

            List<Exception> errors = new();
            foreach (GraphicsBackend backend in new[]
            {
                GraphicsBackend.OpenGLES,
                GraphicsBackend.OpenGL,
                GraphicsBackend.Vulkan,
            }

            )
            {
                if (!this.factories.TryGetValue(backend, out Func<IGraphicsDriverHost, nint, IOpenHarmonyGraphicsBackend> create))
                {
                    continue;
                }

                try
                {
                    return create(host, window);
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            throw new AggregateException("No OpenHarmony graphics backend could start.", errors);
        }

        public static OpenHarmonyGraphicsDrivers CreateDefault()
        {
            OpenHarmonyGraphicsDrivers drivers = new();
            foreach (GraphicsBackend backend in new[]
            {
                GraphicsBackend.OpenGLES,
                GraphicsBackend.OpenGL,
                GraphicsBackend.Vulkan,
            }

            )
            {
                drivers.Register(backend, (host, window) => OpenHarmonyGraphicsBackend.Create(backend, host, window));
            }

            return drivers;
        }
    }
}
