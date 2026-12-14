using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.OpenBSD;

internal static unsafe class OpenBSDInterop
{
    internal static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    internal static readonly bool IsOpenBSD = Detect();

    private static bool Detect()
    {
        byte* value = stackalloc byte[2048];
        try { return uname(value) == 0 && Marshal.PtrToStringAnsi((nint)value) == "OpenBSD"; }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    internal static bool TryLoad(string name, out nint handle) => (handle = dlopen(name, 2)) != 0;
    internal static bool TryGetExport(nint handle, string name, out nint address) =>
        (address = handle == 0 ? 0 : dlsym(handle, name)) != 0;
    internal static void Free(nint handle) { if (handle != 0) dlclose(handle); }

    [DllImport("libc", CallingConvention = CallingConvention.Cdecl)] private static extern int uname(byte* name);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)] private static extern nint dlopen(string name, int flags);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)] private static extern nint dlsym(nint handle, string name);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)] private static extern int dlclose(nint handle);
}
