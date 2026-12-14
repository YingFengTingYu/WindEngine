using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

// Native toolkits retain these process-lifetime callbacks after the managed
// registration call has returned. Keep the non-generic C ABI delegates alive;
// classic Mono cannot use a reverse P/Invoke pointer from UnmanagedCallersOnly.
internal static unsafe class FreeBSDCallbacks
{
    private static readonly List<Delegate> roots = new();

    internal static nint Root(Delegate callback)
    {
        lock (roots)
            roots.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback3_1(nint arg0, nint arg1, nint arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback7_1(nint arg0, nint arg1, uint arg2, nint arg3, int arg4, int arg5, nint arg6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback2_1(nint arg0, nint arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_1(nint arg0, nint arg1, uint arg2, int arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback3_2(nint arg0, nint arg1, uint arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback4_1(nint arg0, nint arg1, nint arg2, int arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback8_1(nint arg0, nint arg1, uint arg2, uint arg3, nint arg4, int arg5, int arg6, int arg7);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_2(nint arg0, nint arg1, uint arg2, uint arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback6_1(nint arg0, nint arg1, uint arg2, int arg3, int arg4, int arg5);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_3(nint arg0, nint arg1, int arg2, int arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback4_2(nint arg0, nint arg1, int arg2, int arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback6_2(nint arg0, nint arg1, uint arg2, nint arg3, int arg4, int arg5);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback4_3(nint arg0, nint arg1, uint arg2, nint arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback6_3(nint arg0, nint arg1, uint arg2, uint arg3, uint arg4, uint arg5);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback4_4(nint arg0, nint arg1, uint arg2, uint arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback4_5(nint arg0, nint arg1, uint arg2, int arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_4(nint arg0, nint arg1, uint arg2, nint arg3, uint arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback7_2(nint arg0, nint arg1, nint arg2, nint arg3, nint arg4, nint arg5, nint arg6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback1_1(nint arg0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Callback2_2(nint arg0, nint arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_6(nint arg0, nint arg1, nint arg2, int arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback3_3(nint arg0, nint arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback5_7(nint arg0, nint arg1, uint arg2, int arg3, uint arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback7_3(nint arg0, nint arg1, uint arg2, uint arg3, uint arg4, uint arg5, uint arg6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Callback3_4(nint arg0, nint arg1, nint arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback10_1(nint arg0, nint arg1, int arg2, int arg3, int arg4, int arg5, int arg6, nint arg7, nint arg8, int arg9);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Callback8_2(nint arg0, nint arg1, nint arg2, nint arg3, nint arg4, nint arg5, nint arg6, nint arg7);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint Callback7_4(nint arg0, nint arg1, nint arg2, nint arg3, nint arg4, nint arg5, nint arg6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Callback8_3(nint arg0, nint arg1, nint arg2, nint arg3, nint arg4, nint arg5, nint arg6, nint arg7);
}
