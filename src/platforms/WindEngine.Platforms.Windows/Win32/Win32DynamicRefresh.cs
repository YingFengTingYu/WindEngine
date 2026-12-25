using System.Runtime.InteropServices;
using WindEngine.App;

namespace WindEngine.Platforms.Windows;

internal sealed class Win32DynamicRefresh : IDynamicRefresh
{
    private readonly nint window;
    private readonly Win32Compositor compositor;
    private readonly bool available;
    private bool requested;

    internal Win32DynamicRefresh(nint window, bool allow, Win32Compositor compositor)
    {
        this.window = window;
        this.compositor = compositor;
        available = compositor.Prepare(allow);
    }

    public bool IsForeground => Win32Native.IsWindowVisible(window) && Win32Native.GetForegroundWindow() == window;

    public double Read(out double ceiling)
    {
        var rate = Win32RefreshRate.Current(window);
        ceiling = rate.DynamicCeiling;
        return rate.Nominal;
    }

    public bool SetBoost(bool enable)
    {
        if (enable == requested) return true;
        if (!available || !compositor.SetBoost(enable)) return false;
        requested = enable;
        return true;
    }
}

// V-blank virtualization is a one-way process choice. All game windows share a single
// compositor hint and only the last active window releases it.
internal sealed unsafe class Win32Compositor(Func<int, bool> supportsBuild, Func<string, string, nint> resolve)
{
    internal static readonly Win32Compositor Shared = new(
        static build => OperatingSystem.IsWindowsVersionAtLeast(10, 0, build), ResolveSystemExport);

    private readonly object gate = new();
    private bool prepared;
    private delegate* unmanaged[Stdcall]<int, int> boost;
    private int users;

    internal bool Prepare(bool allow)
    {
        lock (gate)
        {
            if (prepared) return allow && boost != null;
            prepared = true;
            // Never load a DLL or inspect an export on an unsupported OS. Both calls
            // must be available before committing to the irreversible DXGI change.
            if (!allow || !supportsBuild(22502)) return false;
            var disable = (delegate* unmanaged[Stdcall]<int>)resolve("dxgi.dll", "DXGIDisableVBlankVirtualization");
            if (disable == null || !supportsBuild(22000)) return false;
            var request = (delegate* unmanaged[Stdcall]<int, int>)resolve("dcomp.dll", "DCompositionBoostCompositorClock");
            if (request == null || disable() != 0) return false;
            boost = request;
            return true;
        }
    }

    internal bool SetBoost(bool enable)
    {
        lock (gate)
        {
            if (boost == null || (!enable && users == 0)) return false;
            if (users == (enable ? 0 : 1) && boost(enable ? 1 : 0) != 0) return false;
            users += enable ? 1 : -1;
            return true;
        }
    }

    private static nint ResolveSystemExport(string library, string name)
    {
        // Successful lookups retain the system module for the process lifetime.
        if (!NativeLibrary.TryLoad(library, typeof(Win32Compositor).Assembly, DllImportSearchPath.System32, out nint module))
            return 0;
        if (NativeLibrary.TryGetExport(module, name, out nint address)) return address;
        NativeLibrary.Free(module);
        return 0;
    }
}
