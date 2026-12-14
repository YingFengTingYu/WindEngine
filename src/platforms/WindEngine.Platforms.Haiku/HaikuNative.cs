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
#if NETSTANDARD2_1
    // Classic Mono consumes the same pointer table through ordinary Cdecl delegates.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int OpenCallback(byte* arg0, int arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int PollCallback(HaikuEvent* arg0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int StatusCallback(int* arg0, int* arg1, int* arg2, int* arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int LockGLCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void UnlockGLCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SwapCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint ProcCallback(byte* arg0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void ResizeCallback(int arg0, int arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void FullScreenCallback(int arg0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadClipboardCallback(byte* arg0, int arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int WriteClipboardCallback(byte* arg0, int arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SetCursorCallback(int arg0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint WindowCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int AudioCallback(int arg0, short* arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DirectoryCallback(int arg0, byte* arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int BeginFilePanelCallback(int arg0, byte* arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadFilePanelCallback(int arg0, byte* arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int DesktopActionCallback(int arg0, byte* arg1, byte* arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int NotifyCallback(byte* arg0, byte* arg1, byte* arg2, byte* arg3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadJoysticksCallback(HaikuJoystick* arg0, int arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int MicrophoneCallback(int arg0, short* arg1, int arg2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int SetCustomCursorCallback(byte* arg0, int arg1, int arg2, int arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SetImeCallback(int arg0, int arg1, int arg2, int arg3, int arg4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadImeCallback(byte* arg0, int arg1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int HasRetraceCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SwapSyncedCallback();

    internal OpenCallback Open;
    internal PollCallback Poll;
    internal StatusCallback Status;
    internal LockGLCallback LockGL;
    internal UnlockGLCallback UnlockGL;
    internal SwapCallback Swap;
    internal ProcCallback Proc;
    internal ResizeCallback Resize;
    internal FullScreenCallback FullScreen;
    internal ReadClipboardCallback ReadClipboard;
    internal WriteClipboardCallback WriteClipboard;
    internal SetCursorCallback SetCursor;
    internal WindowCallback Window;
    internal AudioCallback Audio;
    internal DirectoryCallback Directory;
    internal BeginFilePanelCallback BeginFilePanel;
    internal ReadFilePanelCallback ReadFilePanel;
    internal DesktopActionCallback DesktopAction;
    internal NotifyCallback Notify;
    internal ReadJoysticksCallback ReadJoysticks;
    internal MicrophoneCallback Microphone;
    internal SetCustomCursorCallback SetCustomCursor;
    internal SetImeCallback SetIme;
    internal ReadImeCallback ReadIme;
    internal HasRetraceCallback HasRetrace;
    internal SwapSyncedCallback SwapSynced;

    internal static HaikuNative FromPointer(nint pointer)
    {
        const int headerSize = 2 * sizeof(uint);
        uint minimumSize = headerSize + 15 * (uint)sizeof(nint);
        if (pointer == 0 || ((uint*)pointer)[0] != 1 || ((uint*)pointer)[1] < minimumSize)
            throw new InvalidOperationException("This game requires a WindEngine Haiku launcher (ABI 1).");
        uint count = (((uint*)pointer)[1] - headerSize) / (uint)sizeof(nint);
        nint* functions = (nint*)((byte*)pointer + headerSize);
        return new HaikuNative
        {
            Open = ReadCallback<OpenCallback>(functions, count, 0),
            Poll = ReadCallback<PollCallback>(functions, count, 1),
            Status = ReadCallback<StatusCallback>(functions, count, 2),
            LockGL = ReadCallback<LockGLCallback>(functions, count, 3),
            UnlockGL = ReadCallback<UnlockGLCallback>(functions, count, 4),
            Swap = ReadCallback<SwapCallback>(functions, count, 5),
            Proc = ReadCallback<ProcCallback>(functions, count, 6),
            Resize = ReadCallback<ResizeCallback>(functions, count, 7),
            FullScreen = ReadCallback<FullScreenCallback>(functions, count, 8),
            ReadClipboard = ReadCallback<ReadClipboardCallback>(functions, count, 9),
            WriteClipboard = ReadCallback<WriteClipboardCallback>(functions, count, 10),
            SetCursor = ReadCallback<SetCursorCallback>(functions, count, 11),
            Window = ReadCallback<WindowCallback>(functions, count, 12),
            Audio = ReadCallback<AudioCallback>(functions, count, 13),
            Directory = ReadCallback<DirectoryCallback>(functions, count, 14),
            BeginFilePanel = ReadCallback<BeginFilePanelCallback>(functions, count, 15),
            ReadFilePanel = ReadCallback<ReadFilePanelCallback>(functions, count, 16),
            DesktopAction = ReadCallback<DesktopActionCallback>(functions, count, 17),
            Notify = ReadCallback<NotifyCallback>(functions, count, 18),
            ReadJoysticks = ReadCallback<ReadJoysticksCallback>(functions, count, 19),
            Microphone = ReadCallback<MicrophoneCallback>(functions, count, 20),
            SetCustomCursor = ReadCallback<SetCustomCursorCallback>(functions, count, 21),
            SetIme = ReadCallback<SetImeCallback>(functions, count, 22),
            ReadIme = ReadCallback<ReadImeCallback>(functions, count, 23),
            HasRetrace = ReadCallback<HasRetraceCallback>(functions, count, 24),
            SwapSynced = ReadCallback<SwapSyncedCallback>(functions, count, 25),
        };
    }

    private static T ReadCallback<T>(nint* functions, uint count, uint index) where T : Delegate
    {
        if (index >= count || functions[index] == 0)
        {
            if (index >= 15) return null;
            throw new InvalidOperationException("The Haiku launcher has an incomplete ABI 1 table.");
        }
        return Marshal.GetDelegateForFunctionPointer<T>(functions[index]);
    }
#else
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

    internal delegate* unmanaged[Cdecl]<int, byte*, int> BeginFilePanel;
    internal delegate* unmanaged[Cdecl]<int, byte*, int, int> ReadFilePanel;
    internal delegate* unmanaged[Cdecl]<int, byte*, byte*, int> DesktopAction;
    internal delegate* unmanaged[Cdecl]<byte*, byte*, byte*, byte*, int> Notify;

    internal delegate* unmanaged[Cdecl]<HaikuJoystick*, int, int> ReadJoysticks;

    internal delegate* unmanaged[Cdecl]<int, short*, int, int> Microphone;

    internal delegate* unmanaged[Cdecl]<byte*, int, int, int, int, int> SetCustomCursor;

    internal delegate* unmanaged[Cdecl]<int, int, int, int, int, void> SetIme;
    internal delegate* unmanaged[Cdecl]<byte*, int, int> ReadIme;

    internal delegate* unmanaged[Cdecl]<int> HasRetrace;
    internal delegate* unmanaged[Cdecl]<void> SwapSynced;

    internal static HaikuNative FromPointer(nint pointer)
    {
        uint minimumSize = (uint)(2 * sizeof(uint) + 15 * sizeof(nint));
        if (pointer == 0 || ((uint*)pointer)[0] != 1 || ((uint*)pointer)[1] < minimumSize)
            throw new InvalidOperationException("This game requires a WindEngine Haiku launcher (ABI 1).");
        HaikuNative result = default;
        // Older launchers' table ends after Directory. Round down incomplete pointer tails.
        uint size = Math.Min(((uint*)pointer)[1], (uint)sizeof(HaikuNative));
        uint copied = minimumSize + (size - minimumSize) / (uint)sizeof(nint) * (uint)sizeof(nint);
        System.Buffer.MemoryCopy((void*)pointer, &result, sizeof(HaikuNative), copied);
        return result;
    }
#endif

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
