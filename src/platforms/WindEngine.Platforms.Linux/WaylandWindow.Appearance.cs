using WindEngine.Input;
using WindEngine.Graphics.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using StbImageSharp;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private uint iconManagerName, foreignName;
    private nint iconManager, exporter, exported;
    private string foreignParent = "";
    private readonly SortedSet<int> iconSizes = new();

    internal string PortalParent => Volatile.Read(ref foreignParent);

    private static readonly nint* IconManagerListener = Listener(
        IconSizeAddress,
        IconDoneAddress);
    private static readonly nint* ExportedListener =
        Listener(ForeignHandleAddress);

    private void CreateAppearanceExtensions()
    {
        if (iconManagerName != 0)
        {
            iconManager = Bind(iconManagerName, Protocol.IconManager, 1);
            Listen(iconManager, IconManagerListener);
        }
        if (foreignName != 0)
        {
            exporter = Bind(foreignName, Protocol.Exporter, 1);
            exported = New(exporter, 1, Protocol.Exported, 1, surface);
            Listen(exported, ExportedListener);
        }
    }

    private void DisposeAppearanceExtensions()
    {
        Volatile.Write(ref foreignParent, "");
        if (exported != 0) Destroy(ref exported);
        if (exporter != 0) Destroy(ref exporter);
        if (iconManager != 0) Destroy(ref iconManager);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void IconDoneCallback(nint handle, nint proxy);
    private static nint IconDoneAddress => IconDoneThunk.Address;
    private static class IconDoneThunk
    {
        private static readonly IconDoneCallback Handler = IconDone;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void IconDone(nint handle, nint proxy) { }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void IconSizeCallback(nint handle, nint proxy, int size);
    private static nint IconSizeAddress => IconSizeThunk.Address;
    private static class IconSizeThunk
    {
        private static readonly IconSizeCallback Handler = IconSize;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void IconSize(nint handle, nint proxy, int size)
    {
        var window = Owner(handle);
        if (size is > 0 and <= 512 && window.iconSizes.Count < 16) window.iconSizes.Add(size);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ForeignHandleCallback(nint handle, nint proxy, nint name);
    private static nint ForeignHandleAddress => ForeignHandleThunk.Address;
    private static class ForeignHandleThunk
    {
        private static readonly ForeignHandleCallback Handler = ForeignHandle;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ForeignHandle(nint handle, nint proxy, nint name)
    {
        if (Marshal.PtrToStringUTF8(name) is { Length: > 0 and <= 4096 } value)
            Volatile.Write(ref Owner(handle).foreignParent, "wayland:" + value);
    }

    private bool EnsureShm()
    {
        if (cursorShm != 0) return true;
        if (shmName == 0) return false;
        cursorShm = Bind(shmName, Protocol.Shm, 1);
        Listen(cursorShm, ShmListener);
        return true;
    }

    private static bool TryReadPng(ReadOnlyMemory<byte> png, int w, int h, int max, out byte[] pixels)
    {
        pixels = null;
        if (png.IsEmpty || png.Length > 16 * 1024 * 1024 || w < 1 || h < 1 || w > max || h > max) return false;
        try
        {
            using var stream = new MemoryStream(png.ToArray(), writable: false);
            if (ImageInfo.FromStream(stream) is not { } info || info.Width != w || info.Height != h) return false;
            stream.Position = 0;
            var result = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (result.Width != w || result.Height != h || result.Data.Length != w * h * 4) return false;
            pixels = result.Data;
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }

    private nint PixelBuffer(ReadOnlySpan<uint> image, int w, int h)
    {
        if (!EnsureShm()) return 0;
        try
        {
            int fd = memfd_create("wind-wayland-shm", 1); // CLOEXEC, no on-disk asset file.
            if (fd < 0) return 0;
            using var handle = new SafeFileHandle((nint)fd, ownsHandle: true);
            using var file = new FileStream(handle, FileAccess.Write);
            file.Write(MemoryMarshal.AsBytes(image));
            file.Flush();
            nint* poolArgs = stackalloc nint[3] { 0, fd, image.Length * sizeof(uint) };
            nint pool = Required(wl_proxy_marshal_array_flags(cursorShm, 0, Protocol.ShmPool, 1, 0, poolArgs));
            try
            {
                // WL_SHM_FORMAT_ARGB8888 consists of one native-endian AARRGGBB word per pixel.
                nint* args = stackalloc nint[6] { 0, 0, w, h, w * sizeof(uint), 0 };
                return Required(wl_proxy_marshal_array_flags(pool, 0, Protocol.Buffer, 1, 0, args));
            }
            finally { _ = MarshalRequest(pool, 1, flags: DestroyFlag); }
        }
        catch (Exception error) when (error is IOException or EntryPointNotFoundException) { return 0; }
    }

    private static uint Argb(ReadOnlySpan<byte> rgba, int i)
    {
        int a = BclCompat.ReadAt(rgba, i + 3);
        return ((uint)a << 24) | ((uint)((BclCompat.ReadAt(rgba, i) * a + 127) / 255) << 16)
            | ((uint)((BclCompat.ReadAt(rgba, i + 1) * a + 127) / 255) << 8) | (uint)((BclCompat.ReadAt(rgba, i + 2) * a + 127) / 255);
    }

    private bool TryCustomCursor(CursorRequest request)
    {
        if (!TryReadPng(request.Png, request.Width, request.Height, 256, out byte[] raw)) return false;
        var argb = new uint[request.Width * request.Height];
        for (int i = 0; i < argb.Length; ++i) argb[i] = Argb(raw, i * 4);
        nint buffer = PixelBuffer(argb, request.Width, request.Height);
        if (buffer == 0) return false;
        try
        {
            CommitCursor(buffer, request.Width, request.Height, Math.Clamp(request.HotSpotX, 0, request.Width - 1),
                Math.Clamp(request.HotSpotY, 0, request.Height - 1));
            return true;
        }
        finally { Destroy(ref buffer); }
    }

    internal void SetIcon(ReadOnlyMemory<byte> encoded, int w, int h)
    {
        if (iconManager == 0 || toplevel == 0) return;
        nint* set = stackalloc nint[2] { toplevel, 0 };
        if (encoded.IsEmpty) { _ = MarshalRequest(iconManager, 2, set); return; }
        if (!TryReadPng(encoded, w, h, 512, out byte[] raw)) return;
        List<nint> buffers = [];
        nint icon = New(iconManager, 1, Protocol.Icon, 1);
        try
        {
            int max = Math.Max(w, h);
            int[] sides = iconSizes.Count == 0 ? [max] : iconSizes.Append(max).Distinct().ToArray();
            nint* add = stackalloc nint[2] { 0, 1 };
            foreach (int side in sides)
            {
                int destW = Math.Max(1, w * side / max), destH = Math.Max(1, h * side / max);
                int dx = (side - destW) / 2, dy = (side - destH) / 2;
                uint[] square = new uint[side * side];
                for (int y = 0; y < destH; ++y)
                    for (int x = 0; x < destW; ++x)
                        square[(y + dy) * side + x + dx] = Argb(raw, (y * h / destH * w + x * w / destW) * 4);
                nint buffer = PixelBuffer(square, side, side);
                if (buffer == 0) continue;
                buffers.Add(buffer);
                add[0] = buffer;
                _ = MarshalRequest(icon, 2, add);
            }
            if (buffers.Count == 0) return;
            set[1] = icon;
            _ = MarshalRequest(iconManager, 2, set);
        }
        finally
        {
            // Icon protocol requires its wl_buffers to outlive the icon object.
            Destroy(ref icon);
            foreach (nint handle in buffers) _ = MarshalRequest(handle, 0, flags: DestroyFlag);
        }
    }

    [DllImport("libc", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    private static extern int memfd_create(string name, uint flags);
}
