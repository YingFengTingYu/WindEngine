using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WindEngine.Platforms.FreeBSD;

internal static unsafe class FreeBSDInterop
{
#if NETSTANDARD2_1
    internal static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    internal static int LastError() => Marshal.GetLastWin32Error();

    private const string LibC = "libc.so.7";
    private const int RtldNow = 2;
    internal static readonly bool IsFreeBSD = DetectFreeBSD();

    private static bool DetectFreeBSD()
    {
        // Classic Mono's RuntimeInformation does not consistently distinguish
        // BSD from other Unix implementations. FreeBSD exposes this system value.
        byte* value = stackalloc byte[32];
        nuint size = 32;
        try
        {
            return sysctlbyname("kern.ostype", value, &size, null, 0) == 0 &&
                   size == 8 && new ReadOnlySpan<byte>(value, 8).SequenceEqual("FreeBSD\0"u8);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    internal static bool TryLoad(string library, out nint handle)
        => (handle = dlopen(library, RtldNow)) != 0;

    internal static nint Load(string library) => TryLoad(library, out nint handle)
        ? handle : throw new DllNotFoundException(library);

    internal static bool TryGetExport(nint handle, string name, out nint result)
        => (result = handle == 0 ? 0 : dlsym(handle, name)) != 0;

    internal static nint GetExport(nint handle, string name) => TryGetExport(handle, name, out nint address)
        ? address : throw new EntryPointNotFoundException(name);

    internal static void Free(nint handle) => dlclose(handle);

    // Resolve the runtime linker's own exported functions in the global scope.
    // The similarly named libc symbols are weak stubs and are not safe to bind
    // directly with dlsym on the libc handle.
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint dlopen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint dlsym(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport("__Internal", CallingConvention = CallingConvention.Cdecl)]
    private static extern int dlclose(nint handle);
    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl)]
    private static extern int sysctlbyname([MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        void* oldValue, nuint* oldLength, void* newValue, nuint newLength);
    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl)]
    private static extern void* calloc(nuint count, nuint size);
    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl)]
    private static extern void* malloc(nuint size);

    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    private static extern int ftruncate(SafeFileHandle handle, long length);
    [DllImport(LibC, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    private static extern nint pwrite(SafeFileHandle handle, void* bytes, nuint length, long offset);

    internal static void WritePixels(SafeFileHandle handle, ReadOnlySpan<byte> bytes)
    {
        if (ftruncate(handle, bytes.Length) != 0)
            throw new IOException($"ftruncate failed (errno {LastError()}).");
        fixed (byte* pixel = &BclCompat.PinReadOnly(bytes))
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                nint result = pwrite(handle, pixel + offset, (nuint)(bytes.Length - offset), offset);
                if (result > 0) { offset += (int)result; continue; }
                int error = LastError();
                if (result < 0 && error == 4) continue; // EINTR
                throw new IOException($"pwrite failed (errno {error}).");
            }
        }
    }

    internal static void* Allocate(nuint count, nuint size, bool clear)
    {
        void* ptr = clear ? calloc(count, size) : malloc(checked(count * size));
        if (ptr == null) throw new OutOfMemoryException();
        return ptr;
    }
#else
    internal static Encoding Latin1 => Encoding.Latin1;
    internal static int LastError() => Marshal.GetLastPInvokeError();
    internal static void WritePixels(SafeFileHandle handle, ReadOnlySpan<byte> bytes)
    {
        RandomAccess.SetLength(handle, bytes.Length);
        RandomAccess.Write(handle, bytes, 0);
    }

    internal static bool IsFreeBSD => OperatingSystem.IsFreeBSD();
    internal static bool TryLoad(string library, out nint handle) => NativeLibrary.TryLoad(library, out handle);
    internal static nint Load(string library) => NativeLibrary.Load(library);
    internal static bool TryGetExport(nint handle, string name, out nint result) => NativeLibrary.TryGetExport(handle, name, out result);
    internal static nint GetExport(nint handle, string name) => NativeLibrary.GetExport(handle, name);
    internal static void Free(nint handle) => NativeLibrary.Free(handle);
    internal static void* Allocate(nuint count, nuint size, bool clear) => clear
        ? NativeMemory.AllocZeroed(count, size) : NativeMemory.Alloc(count, size);
#endif
}
