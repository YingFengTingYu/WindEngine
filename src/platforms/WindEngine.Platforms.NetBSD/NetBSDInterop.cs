using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.NetBSD;

internal static unsafe class NetBSDInterop
{
    internal const string LibC = "libc.so.12";
    internal static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    internal static int LastError() => Marshal.GetLastWin32Error();
    internal static readonly bool IsNetBSD = DetectNetBSD();

    private static bool DetectNetBSD()
    {
        byte* value = stackalloc byte[32];
        nuint size = 32;
        try
        {
            return sysctlbyname("kern.ostype", value, &size, null, 0) == 0 &&
                size == 7 && new ReadOnlySpan<byte>(value, 7).SequenceEqual("NetBSD\0"u8);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sysctlbyname([MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        void* oldValue, nuint* oldLength, void* newValue, nuint newLength);
}
