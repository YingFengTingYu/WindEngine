using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan;

internal static class VulkanLoaderExports
{
    internal static nint Get(nint loader, string name)
    {
#if NETSTANDARD2_1
        nint address;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            address = GetProcAddress(loader, name);
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            address = DarwinSymbol(loader, name);
        }
        else
        {
            try { address = UnixSymbol(loader, name); }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
            {
                try { address = LinuxLibDlSymbol(loader, name); }
                catch (Exception fallback) when (fallback is DllNotFoundException or EntryPointNotFoundException)
                { address = 0; }
            }
            if (address == 0)
            {
                // FreeBSD libc exposes a weak dlsym stub. The rtld implementation
                // is found in the main process's global symbol scope under Mono.
                try { address = ProcessSymbol(loader, name); }
                catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { }
            }
        }
        return address != 0 ? address : throw new EntryPointNotFoundException(name);
#else
        return NativeLibrary.GetExport(loader, name);
#endif
    }

#if NETSTANDARD2_1
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern nint GetProcAddress(nint library, string name);

    [DllImport("libc", EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint UnixSymbol(nint library, string name);

    // On older glibc, dlsym is in libdl instead of libc.
    [DllImport("libdl.so.2", EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint LinuxLibDlSymbol(nint library, string name);

    [DllImport("__Internal", EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint ProcessSymbol(nint library, string name);

    [DllImport("libSystem.B.dylib", EntryPoint = "dlsym", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint DarwinSymbol(nint library, string name);
#endif
}
