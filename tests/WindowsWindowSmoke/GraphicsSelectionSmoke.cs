using System.Runtime.InteropServices;
using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Windows;
using static WindEngine.Graphics.Rendering.GraphicsBackend;

internal static class GraphicsSelectionSmoke
{
    internal static void Run()
    {
        bool x86 = RuntimeInformation.ProcessArchitecture == Architecture.X86;
        List<GraphicsBackend> expected = new();
        if (OperatingSystem.IsWindowsVersionAtLeast(10)) expected.Add(Direct3D12);
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) expected.Add(Direct3D11);
        expected.Add(Vulkan);
        if (OperatingSystem.IsWindowsVersionAtLeast(6)) expected.Add(Direct3D10);
        expected.Add(Direct3D9);
        expected.Add(OpenGL);
        if (x86) expected.Add(Direct3D8);
        if (!WindowsGraphicsDrivers.CreateDefault().RegisteredBackends.SequenceEqual(expected))
            throw new Exception("Unexpected Windows registration order.");

        var data = Directory.CreateTempSubdirectory("WindEngine-selection-");
        try
        {
            var options = new WindowOptions("Graphics selection", data.FullName) { Width = 320, Height = 180, EnableAudio = false };
            var registry = new UserDataRegistry(GameStorage.InDirectory(data.FullName).UserData);
            const string key = "graphics.backend";
            registry.SetString(key, "vulkan");
            List<GraphicsBackend> attempts = new();
            var drivers = new WindowsGraphicsDrivers()
                .Register(Direct3D8, _ => { attempts.Add(Direct3D8); throw new DllNotFoundException(); })
                .Register(Direct3D12, _ => { attempts.Add(Direct3D12); throw new COMException(); })
                .Register(Direct3D11, host => { attempts.Add(Direct3D11); return new D3D11WindowsGraphicsBackend(host); })
                .Register(Vulkan, _ => { attempts.Add(Vulkan); throw new EntryPointNotFoundException(); });

            using (var host = new WindowsHost(options, drivers, registry))
            {
                GraphicsBackend[] wanted = x86 ? [Vulkan, Direct3D8, Direct3D12, Direct3D11] : [Vulkan, Direct3D12, Direct3D11];
                if (host.GraphicsBackendName != "Direct3D11" || !attempts.SequenceEqual(wanted) || registry.GetString(key) != "vulkan")
                    throw new Exception("Saved preference, process architecture or fallback order was ignored.");
            }

            attempts.Clear();
            try
            {
                using var unexpected = new WindowsHost(options with { Backend = Direct3D12 }, drivers, registry);
                throw new Exception("An explicit device failure was ignored.");
            }
            catch (COMException) when (attempts.SequenceEqual([Direct3D12])) { }

            registry.SetString(key, x86 ? "Metal" : "Direct3D8");
            using var automatic = new WindowsHost(options, registry: registry);
            if (!expected.Any(backend => backend.ToString() == automatic.GraphicsBackendName))
                throw new Exception("Auto returned an unavailable device.");
            Console.WriteLine($"PASS {RuntimeInformation.ProcessArchitecture}: {string.Join(" > ", expected)}, Auto={automatic.GraphicsBackendName}");
        }
        finally { data.Delete(true); }
    }
}
