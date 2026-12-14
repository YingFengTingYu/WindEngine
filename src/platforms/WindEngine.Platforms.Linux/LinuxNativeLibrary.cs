#if NETSTANDARD2_1
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

// Mono does not provide System.Runtime.InteropServices.NativeLibrary. Load the
// same system libraries as modern .NET, using the platform dynamic loader.
internal static class NativeLibrary
{
    internal static nint Load(string name) =>
        TryLoad(name, out nint handle) ? handle : throw new DllNotFoundException(name);

    internal static bool TryLoad(string name, out nint handle)
    {
        try { handle = LibC.Open(name, 2); }
        catch (DllNotFoundException) { handle = LibDl.Open(name, 2); }
        catch (EntryPointNotFoundException) { handle = LibDl.Open(name, 2); }
        return handle != 0;
    }

    internal static nint GetExport(nint handle, string name) =>
        TryGetExport(handle, name, out nint result) ? result : throw new EntryPointNotFoundException(name);

    internal static bool TryGetExport(nint handle, string name, out nint result)
    {
        // dlsym with a null handle would search process-global symbols.
        result = 0;
        if (handle == 0) return false;
        try { result = LibC.Symbol(handle, name); }
        catch (DllNotFoundException) { result = LibDl.Symbol(handle, name); }
        catch (EntryPointNotFoundException) { result = LibDl.Symbol(handle, name); }
        return result != 0;
    }

    internal static void Free(nint handle)
    {
        if (handle == 0) return;
        try { LibC.Close(handle); }
        catch (DllNotFoundException) { LibDl.Close(handle); }
        catch (EntryPointNotFoundException) { LibDl.Close(handle); }
    }

    private static class LibC
    {
        [DllImport("libc", EntryPoint = "dlopen")] internal static extern nint Open(string name, int flags);
        [DllImport("libc", EntryPoint = "dlsym")] internal static extern nint Symbol(nint handle, string name);
        [DllImport("libc", EntryPoint = "dlclose")] internal static extern int Close(nint handle);
    }

    private static class LibDl
    {
        [DllImport("libdl.so.2", EntryPoint = "dlopen")] internal static extern nint Open(string name, int flags);
        [DllImport("libdl.so.2", EntryPoint = "dlsym")] internal static extern nint Symbol(nint handle, string name);
        [DllImport("libdl.so.2", EntryPoint = "dlclose")] internal static extern int Close(nint handle);
    }
}
#endif
