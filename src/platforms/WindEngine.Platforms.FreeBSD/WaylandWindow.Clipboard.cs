using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.FreeBSD;

internal sealed unsafe partial class WaylandWindow
{
    private const string Utf8Mime = "text/plain;charset=utf-8";
    private const string Utf8LegacyMime = "UTF8_STRING";
    private const string PlainMime = "text/plain";
    private const int ClipboardLimit = 16 * 1024 * 1024;
    private const int TransferTimeoutMs = 2500;
    private const int CloseOnExec = 0x00100000, NonBlock = 0x4;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private uint dataManagerName, dataManagerVersion;
    private uint? clipboardSerial;
    private nint dataManager, dataDevice, selectionOffer, dragOffer, dataSource;
    private readonly Dictionary<nint, string> offers = new();
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private int activeSends;
    private Task<string> pendingRead;
    private nint pendingReadOffer;
    private int selectionGeneration;
    private string ownedClipboardText;

    internal string OwnedClipboardText => OnClipboardThread && HasClipboardFocus ? ownedClipboardText : null;
    private bool OnClipboardThread => display != 0 && ownerThread == Environment.CurrentManagedThreadId;
    private bool HasClipboardFocus => keyboardFocused || pointerFocused;

    private static readonly nint* DataDeviceListener = Listener(
        (nint)(delegate* unmanaged<nint, nint, nint, void>)&NewDataOffer,
        (nint)(delegate* unmanaged<nint, nint, uint, nint, int, int, nint, void>)&DataDragEnter,
        (nint)(delegate* unmanaged<nint, nint, void>)&DataDragLeave,
        (nint)(delegate* unmanaged<nint, nint, uint, int, int, void>)&DataDragMotion,
        (nint)(delegate* unmanaged<nint, nint, void>)&DataDrop,
        (nint)(delegate* unmanaged<nint, nint, nint, void>)&Selection);
    private static readonly nint* OfferListener = Listener(
        (nint)(delegate* unmanaged<nint, nint, nint, void>)&OfferMime,
        (nint)(delegate* unmanaged<nint, nint, uint, void>)&IgnoreDataAction,
        (nint)(delegate* unmanaged<nint, nint, uint, void>)&IgnoreDataAction);
    private static readonly nint* DataSourceListener = Listener(
        (nint)(delegate* unmanaged<nint, nint, nint, void>)&SourceTarget,
        (nint)(delegate* unmanaged<nint, nint, nint, int, void>)&SourceSend,
        (nint)(delegate* unmanaged<nint, nint, void>)&SourceCanceled,
        (nint)(delegate* unmanaged<nint, nint, void>)&IgnoreDataEvent,
        (nint)(delegate* unmanaged<nint, nint, void>)&IgnoreDataEvent,
        (nint)(delegate* unmanaged<nint, nint, uint, void>)&IgnoreDataAction);

    private void RefreshDataDevice()
    {
        if (nativeInput == null) return;
        if (dataManager == 0 && dataManagerName != 0)
            dataManager = Bind(dataManagerName, Protocol.DataManager, Math.Min(dataManagerVersion, 3));
        else if (dataManager != 0 && dataManagerName == 0) DisposeClipboard();
        if (dataDevice != 0 || dataManager == 0 || seat == 0) return;
        dataDevice = New(dataManager, 1, Protocol.DataDevice, wl_proxy_get_version(dataManager), seat);
        Listen(dataDevice, DataDeviceListener);
    }

    private void DisposeDataDevice()
    {
        if (dataDevice != 0)
        {
            ReleaseDevice(dataDevice, 2, 2);
            dataDevice = 0;
        }
        foreach (nint offer in offers.Keys) _ = MarshalRequest(offer, 2, flags: DestroyFlag);
        offers.Clear();
        selectionOffer = dragOffer = 0;
        Interlocked.Increment(ref selectionGeneration);
        ClearSource();
        clipboardSerial = null;
    }

    private void DisposeClipboard()
    {
        DisposeDataDevice();
        if (dataManager != 0) { wl_proxy_destroy(dataManager); dataManager = 0; }
    }

    internal Task<string> ReadClipboard()
    {
        if (!OnClipboardThread || !HasClipboardFocus) return Task.FromResult<string>(null);
        if (ownedClipboardText != null) return Task.FromResult(ownedClipboardText);
        if (selectionOffer == 0 || !offers.TryGetValue(selectionOffer, out string mime) || mime == null)
            return Task.FromResult<string>(null);
        if (pendingRead is { IsCompleted: false })
            return pendingReadOffer == selectionOffer ? pendingRead : Task.FromResult<string>(null);
        int* descriptors = stackalloc int[2];
        if (pipe2(descriptors, CloseOnExec) != 0) return Task.FromResult<string>(null);
        int readFd = descriptors[0], writeFd = descriptors[1];
        if (!SetNonBlocking(readFd))
        {
            _ = close(readFd);
            _ = close(writeFd);
            return Task.FromResult<string>(null);
        }

        nint nativeMime = Marshal.StringToCoTaskMemUTF8(mime);
        try
        {
            nint* args = stackalloc nint[2] { nativeMime, writeFd };
            _ = MarshalRequest(selectionOffer, 1, args);
        }
        finally
        {
            // libwayland duplicated the fd while marshalling the request.
            _ = close(writeFd);
            Marshal.FreeCoTaskMem(nativeMime);
        }
        pendingReadOffer = selectionOffer;
        int generation = Volatile.Read(ref selectionGeneration);
        return pendingRead = Task.Run(() =>
        {
            string text = ReadTransfer(readFd);
            return generation == Volatile.Read(ref selectionGeneration) ? text : null;
        });
    }

    internal bool WriteClipboard(string text)
    {
        if (!OnClipboardThread || !HasClipboardFocus || dataDevice == 0 || !clipboardSerial.HasValue) return false;
        text ??= string.Empty;
        if (Encoding.UTF8.GetByteCount(text) > ClipboardLimit) return false;
        nint next = New(dataManager, 0, Protocol.DataSource, wl_proxy_get_version(dataManager));
        Listen(next, DataSourceListener);
        Advertise(next, Utf8Mime);
        Advertise(next, Utf8LegacyMime);
        Advertise(next, PlainMime);
        nint* args = stackalloc nint[2] { next, (nint)clipboardSerial.Value };
        _ = MarshalRequest(dataDevice, 1, args);
        ClearSource();
        dataSource = next;
        ownedClipboardText = text;
        Interlocked.Increment(ref selectionGeneration);
        return true;
    }

    private static void Advertise(nint source, string mime)
    {
        nint arg = Marshal.StringToCoTaskMemUTF8(mime);
        try { _ = MarshalRequest(source, 0, &arg); }
        finally { Marshal.FreeCoTaskMem(arg); }
    }

    private void ClearSource()
    {
        if (dataSource != 0) _ = MarshalRequest(dataSource, 1, flags: DestroyFlag);
        dataSource = 0;
        ownedClipboardText = null;
    }

    private void ForgetSelection()
    {
        DropOffer(selectionOffer);
        selectionOffer = 0;
        Interlocked.Increment(ref selectionGeneration);
    }

    private void DropOffer(nint offer)
    {
        if (offer != 0 && offers.Remove(offer)) _ = MarshalRequest(offer, 2, flags: DestroyFlag);
    }

    [UnmanagedCallersOnly]
    private static void NewDataOffer(nint handle, nint proxy, nint offer)
    {
        var owner = Owner(handle);
        // An offer is announced together with its MIME types and then classified by selection/enter.
        if (offer != 0 && wl_proxy_add_listener(offer, OfferListener, handle) == 0)
            owner.offers[offer] = null;
        else if (offer != 0) _ = MarshalRequest(offer, 2, flags: DestroyFlag);
    }

    private static int MimeRank(string mime)
    {
        if (string.Equals(Utf8Mime, mime, StringComparison.OrdinalIgnoreCase)) return 3;
        if (mime == Utf8LegacyMime) return 2;
        if (mime == PlainMime) return 1;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void OfferMime(nint handle, nint offer, nint type)
    {
        var owner = Owner(handle);
        string mime = Marshal.PtrToStringUTF8(type);
        if (owner.offers.TryGetValue(offer, out string previous) && MimeRank(mime) > MimeRank(previous))
            owner.offers[offer] = mime;
    }

    [UnmanagedCallersOnly]
    private static void Selection(nint handle, nint proxy, nint offer)
    {
        var owner = Owner(handle);
        if (owner.selectionOffer == offer) return;
        owner.DropOffer(owner.selectionOffer);
        owner.selectionOffer = offer;
        Interlocked.Increment(ref owner.selectionGeneration);
    }

    [UnmanagedCallersOnly]
    private static void DataDragEnter(nint handle, nint proxy, uint serial, nint target, int x, int y, nint offer)
    {
        var owner = Owner(handle);
        if (owner.dragOffer != offer) owner.DropOffer(owner.dragOffer);
        owner.dragOffer = offer; // DnD is not a clipboard selection.
    }

    [UnmanagedCallersOnly]
    private static void DataDragLeave(nint handle, nint proxy)
    {
        var owner = Owner(handle);
        owner.DropOffer(owner.dragOffer);
        owner.dragOffer = 0;
    }

    [UnmanagedCallersOnly] private static void DataDragMotion(nint handle, nint proxy, uint time, int x, int y) { }
    [UnmanagedCallersOnly] private static void DataDrop(nint handle, nint proxy) { }
    [UnmanagedCallersOnly] private static void IgnoreDataAction(nint handle, nint proxy, uint action) { }
    [UnmanagedCallersOnly] private static void IgnoreDataEvent(nint handle, nint proxy) { }
    [UnmanagedCallersOnly] private static void SourceTarget(nint handle, nint proxy, nint mime) { }

    [UnmanagedCallersOnly]
    private static void SourceCanceled(nint handle, nint source)
    {
        var owner = Owner(handle);
        if (owner.dataSource == source) owner.ClearSource();
    }

    [UnmanagedCallersOnly]
    private static void SourceSend(nint handle, nint source, nint mime, int fd)
    {
        var owner = Owner(handle);
        if (fd < 0) return;
        string text = source == owner.dataSource ? owner.ownedClipboardText : null;
        if (text == null || MimeRank(Marshal.PtrToStringUTF8(mime)) == 0 || !SetNonBlocking(fd))
        {
            _ = close(fd);
            return;
        }
        if (Interlocked.Increment(ref owner.activeSends) > 4)
        {
            Interlocked.Decrement(ref owner.activeSends);
            _ = close(fd);
            return;
        }
        _ = Task.Run(() =>
        {
            try { SendTransfer(fd, text); }
            finally { Interlocked.Decrement(ref owner.activeSends); }
        });
    }

    private static string ReadTransfer(int fd)
    {
        try
        {
            using var bytes = new MemoryStream();
            byte* buffer = stackalloc byte[8192];
            var clock = Stopwatch.StartNew();
            while (WaitForPipe(fd, Readable, clock))
            {
                nint read = read_pipe(fd, buffer, 8192);
                if (read == 0) return StrictUtf8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
                if (read < 0)
                {
                    if (Marshal.GetLastPInvokeError() is Interrupted or WouldBlock) continue;
                    return null;
                }
                if (bytes.Length + (int)read > ClipboardLimit) return null;
                bytes.Write(new ReadOnlySpan<byte>(buffer, (int)read));
            }
            return null;
        }
        catch (DecoderFallbackException) { return null; }
        finally { _ = close(fd); }
    }

    private static void SendTransfer(int fd, string text)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            var clock = Stopwatch.StartNew();
            fixed (byte* buffer = bytes)
            {
                int sent = 0;
                while (sent < bytes.Length && WaitForPipe(fd, Writable, clock))
                {
                    nint write = write_pipe(fd, buffer + sent, (nuint)(bytes.Length - sent));
                    if (write < 0)
                    {
                        if (Marshal.GetLastPInvokeError() is Interrupted or WouldBlock) continue;
                        break;
                    }
                    if (write == 0) break;
                    sent += (int)write;
                }
            }
        }
        finally { _ = close(fd); }
    }

    private static bool WaitForPipe(int fd, short events, Stopwatch clock)
    {
        for (int left; (left = TransferTimeoutMs - (int)clock.ElapsedMilliseconds) > 0;)
        {
            var slot = new PollFd { Fd = fd, Events = events };
            int ready = poll(&slot, 1, left);
            if (ready < 0 && Marshal.GetLastPInvokeError() == Interrupted) continue;
            // Read EOF even if only POLLHUP was reported. A disconnected reader is not writable.
            return ready > 0 && (events == Readable ? (slot.Returned & (Readable | 16)) != 0 :
                (slot.Returned & (Writable | Broken)) == Writable);
        }
        return false;
    }

    private static bool SetNonBlocking(int fd)
    {
        int flags = fcntl(fd, 3, 0); // F_GETFL
        return flags >= 0 && fcntl(fd, 4, flags | NonBlock) == 0; // F_SETFL
    }

    [DllImport("libc.so.7")] private static extern int pipe2(int* descriptors, int flags);
    [DllImport("libc.so.7")] private static extern int fcntl(int fd, int command, int argument);
    [DllImport("libc.so.7", EntryPoint = "read", SetLastError = true)] private static extern nint read_pipe(int fd, byte* bytes, nuint count);
    [DllImport("libc.so.7", EntryPoint = "write", SetLastError = true)] private static extern nint write_pipe(int fd, byte* bytes, nuint count);
}
