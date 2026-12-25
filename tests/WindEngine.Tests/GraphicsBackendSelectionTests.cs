using System.ComponentModel;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Rendering.GraphicsBackend;

internal static class GraphicsBackendSelectionTests
{
    public static void Run()
    {
        GraphicsBackend[] order = [OpenGLES, OpenGL, Vulkan];
        List<GraphicsBackend> attempts = new();
        GraphicsBackend Select(GraphicsBackend requested, string saved, Func<GraphicsBackend, GraphicsBackend> start)
        {
            attempts.Clear();
            GraphicsBackend result = GraphicsBackendSelection.Create(requested, saved, order, candidate =>
            {
                attempts.Add(candidate);
                return start(candidate);
            }, out GraphicsBackend active);
            Check(result == active, "active backend differs from the created device");
            return result;
        }

        foreach (string saved in new[] { null, "", "Auto", "Metal", "Vulkan,OpenGL", "999", "unknown" })
        {
            Check(Select(Auto, saved, candidate => candidate) == OpenGLES && attempts.SequenceEqual([OpenGLES]),
                "stale or malformed preference changed the default order");
        }

        Check(Select(Auto, "vULkan", candidate => candidate) == Vulkan && attempts.SequenceEqual([Vulkan]),
            "preferred backend should run first");
        Check(Select(OpenGL, "Vulkan", candidate => candidate) == OpenGL && attempts.SequenceEqual([OpenGL]),
            "explicit request lost to a preference");
        Expect<NotSupportedException>(() => Select(Metal, "OpenGL", candidate => candidate));
        Check(attempts.Count == 0, "unregistered backend reached a factory");

        Exception[] unavailable = [new PlatformNotSupportedException(), new DllNotFoundException(),
            new EntryPointNotFoundException(), new Win32Exception(50), new COMException(), new GraphicsDeviceException("EGL")];
        foreach (Exception error in unavailable)
        {
            Check(Select(Auto, "OpenGL", candidate => candidate == Vulkan ? Vulkan : throw error) == Vulkan
                && attempts.SequenceEqual([OpenGL, OpenGLES, Vulkan]), "preferred backend retried or fallback skipped");
            Check(ReferenceEquals(Expect<Exception>(() => Select(OpenGL, "Vulkan", _ => throw error)), error)
                && attempts.SequenceEqual([OpenGL]), "explicit failure was retried or wrapped");
        }

        Exception[] fatal = [new NullReferenceException(), new ArgumentException(), new InvalidOperationException(),
            new ObjectDisposedException("device"), new OperationCanceledException(), new OutOfMemoryException(),
            new MissingMethodException(), new InvalidDataException(), new AggregateException(new DllNotFoundException())];
        foreach (Exception error in fatal)
        {
            Check(ReferenceEquals(Expect<Exception>(() => Select(Auto, "Vulkan", _ => throw error)), error)
                && attempts.SequenceEqual([Vulkan]), "unexpected error was swallowed");
        }

        AggregateException failure = Expect<AggregateException>(() => Select(Auto, "Vulkan", _ => throw unavailable[attempts.Count - 1]));
        Check(attempts.SequenceEqual([Vulkan, OpenGLES, OpenGL]) && failure.InnerExceptions.Count == 3, "exhaustion order");
        for (int i = 0; i < attempts.Count; i++)
        {
            Exception detail = failure.InnerExceptions[i];
            Check(detail.Message.Contains(attempts[i].ToString()) && detail.InnerException == unavailable[i],
                "diagnostics lost a backend or the original cause");
        }

        Expect<InvalidOperationException>(() => GraphicsBackendSelection.Create<string>(Auto, null, order, _ => null, out _));
    }

    private static T Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
