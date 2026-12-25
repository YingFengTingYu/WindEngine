using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Linux;

internal static class LinuxProfileSmoke
{
    internal static void Run()
    {
        string root = Directory.CreateTempSubdirectory("wind-linux-profile-").FullName;
        try
        {
            string data = Path.Combine(root, "data");
            string cache = Path.Combine(root, "cache-root");
            Directory.CreateDirectory(data);
            string legacy = Path.Combine(data, "settings.json");
            File.WriteAllText(legacy, "{\"graphics.backend\":\"Vulkan\"}");
            var host = new LinuxHost(new LinuxWindowOptions { StorageDirectory = data, CacheRoot = cache });
            var (storage, registry) = host.CreateProfile();
            Require(storage.CacheDirectory == Path.Combine(cache, "cache") && storage.ContentDirectory == Path.Combine(data, "content"), "cache and content roots");
            Require(registry.GetString("graphics.backend") == null && File.Exists(legacy), "ignore settings outside the selected store");
            registry.SetString("graphics.backend", "OpenGL");
            Require(host.CreateProfile().Registry.GetString("graphics.backend") == "OpenGL", "reopen portable settings");
            Require(File.Exists(Path.Combine(data, "userdata", "settings.json")), "portable directory");
            string variable = "XDG_CONFIG_HOME";
            string previous = Environment.GetEnvironmentVariable(variable);
            try
            {
                string config = Path.Combine(root, "config");
                Environment.SetEnvironmentVariable(variable, config);
                var xdg = new LinuxHost(new LinuxWindowOptions { ApplicationId = "Wind.Test" });
                xdg.CreateProfile().Registry.SetString("graphics.backend", "Vulkan");
                Require(File.Exists(Path.Combine(config, "Wind.Test", "settings.json")), "XDG settings directory");
                Require(xdg.CreateProfile().Registry.GetString("graphics.backend") == "Vulkan", "reopen XDG settings");
            }
            finally { Environment.SetEnvironmentVariable(variable, previous); }
            VulkanStartupSmoke.Run(host);
            List<GraphicsBackend> tries = [];
            var driver = LinuxGraphicsSelection.Create(GraphicsBackend.Auto, "OpenGL", candidate =>
            {
                tries.Add(candidate);
                if (candidate != GraphicsBackend.OpenGLES) throw new DllNotFoundException();
                return candidate;
            }, out var active);
            Require(driver == active && tries.SequenceEqual([GraphicsBackend.OpenGL, GraphicsBackend.Vulkan, GraphicsBackend.OpenGLES]), "saved backend then fallback");
            tries.Clear();
            try
            {
                LinuxGraphicsSelection.Create<int>(GraphicsBackend.OpenGL, "Vulkan", candidate =>
                {
                    tries.Add(candidate);
                    throw new DllNotFoundException();
                }, out _);
                throw new Exception("Explicit graphics backend should fail.");
            }
            catch (DllNotFoundException) { Require(tries.SequenceEqual([GraphicsBackend.OpenGL]), "explicit mode never falls back"); }
            tries.Clear();
            try
            {
                LinuxGraphicsSelection.Create<int>(GraphicsBackend.Auto, "Metal", candidate =>
                {
                    tries.Add(candidate);
                    throw new NotSupportedException();
                }, out _);
                throw new Exception("Auto should report failed graphics backends.");
            }
            catch (PlatformNotSupportedException error)
            {
                Require(tries.SequenceEqual([GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES])
                    && error.InnerException is AggregateException { InnerExceptions.Count: 3 }, "default order and diagnostics");
            }
            Console.WriteLine("Linux profile, XDG settings and graphics fallback: PASS");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void Require(bool result, string description)
    {
        if (!result) throw new InvalidOperationException(description);
    }
}
