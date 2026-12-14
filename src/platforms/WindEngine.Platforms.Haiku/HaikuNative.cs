using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Haiku;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct HaikuEvent
{
    internal int Kind, Key, Buttons, Count;
    internal float X, Y, Vertical, Horizontal;
    internal fixed byte Utf8[64];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct HaikuNative
{
    internal uint Version, Size;
    internal delegate* unmanaged[Cdecl]<byte*, int, int, int> Open;
    internal delegate* unmanaged[Cdecl]<HaikuEvent*, int> Poll;
    internal delegate* unmanaged[Cdecl]<int*, int*, int*, int*, int> Status;
    internal delegate* unmanaged[Cdecl]<int> LockGL;
    internal delegate* unmanaged[Cdecl]<void> UnlockGL;
    internal delegate* unmanaged[Cdecl]<void> Swap;
    internal delegate* unmanaged[Cdecl]<byte*, nint> Proc;
    internal delegate* unmanaged[Cdecl]<int, int, void> Resize;
    internal delegate* unmanaged[Cdecl]<int, void> FullScreen;
    internal delegate* unmanaged[Cdecl]<byte*, int, int> ReadClipboard;
    internal delegate* unmanaged[Cdecl]<byte*, int, int> WriteClipboard;
    internal delegate* unmanaged[Cdecl]<int, void> SetCursor;
    internal delegate* unmanaged[Cdecl]<nint> Window;
    internal delegate* unmanaged[Cdecl]<int, short*, int, int> Audio;
    internal delegate* unmanaged[Cdecl]<int, byte*, int, int> Directory;

    internal static HaikuNative FromPointer(nint pointer)
    {
        if (pointer == 0 || ((uint*)pointer)[0] != 1 || ((uint*)pointer)[1] < sizeof(HaikuNative))
            throw new InvalidOperationException("This game requires the matching WindEngine Haiku launcher (ABI 1).");
        return *(HaikuNative*)pointer;
    }

    internal nint GetProcAddress(string name)
    {
        Span<byte> utf8 = stackalloc byte[Encoding.UTF8.GetByteCount(name) + 1];
        Encoding.UTF8.GetBytes(name, utf8);
        utf8[^1] = 0;
        fixed (byte* p = utf8) return Proc(p);
    }

    internal string GetDirectory(int kind)
    {
        Span<byte> buffer = stackalloc byte[4096];
        fixed (byte* p = buffer)
        {
            int count = Directory(kind, p, buffer.Length);
            if (count <= 0 || count > buffer.Length) throw new IOException("Haiku did not return a system directory.");
            return Encoding.UTF8.GetString(buffer[..count]);
        }
    }
}
