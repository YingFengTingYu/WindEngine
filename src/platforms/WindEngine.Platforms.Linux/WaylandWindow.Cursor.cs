using WindEngine.Input;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private const string CursorLib = "libwayland-cursor.so.0";
    private uint shmName, cursorSerial;
    private nint cursorShm, cursorSurface, cursorTheme;
    private bool cursorDirty, cursorUnavailable;
    private CursorRequest cursorRequest = new(MouseCursorType.Normal, default, 0, 0, 0, 0);
    private static readonly nint* ShmListener = Listener(ShmFormatAddress);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorImage { public uint Width, Height, HotX, HotY, Delay; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Cursor { public uint ImageCount; public CursorImage** Images; public nint Name; }

    internal void SetCursor(CursorRequest request)
    {
        if (request == null || request == cursorRequest) return;
        cursorRequest = request;
        cursorDirty = true;
    }

    private void ApplyCursor()
    {
        if (!cursorDirty || !pointerFocused || compositor == 0 || nativeInput == null) return;
        if (cursorShm != 0 && shmName == 0) DisposeCursor();
        if (shmName == 0) return;
        cursorDirty = false;
        try
        {
            if (TryCustomCursor(cursorRequest) || cursorUnavailable) return;
            if (cursorTheme == 0)
            {
                if (!EnsureShm()) return;
                int size = int.TryParse(Environment.GetEnvironmentVariable("XCURSOR_SIZE"), out int configured)
                    ? Math.Clamp(configured, 8, 128) : 24;
                string theme = Environment.GetEnvironmentVariable("XCURSOR_THEME");
                cursorTheme = wl_cursor_theme_load(string.IsNullOrWhiteSpace(theme) ? null : theme, size, cursorShm);
                if (cursorTheme == 0) { DisposeCursor(); cursorUnavailable = true; return; }
            }
            Cursor* cursor = cursorRequest.Type switch
            {
                MouseCursorType.Link => FindCursor("pointer", "hand2"),
                MouseCursorType.Text => FindCursor("text", "xterm"),
                _ => FindCursor("default", "left_ptr")
            };
            if (cursor == null) cursor = FindCursor("default", "left_ptr");
            if (cursor == null) return;
            CursorImage* image = cursor->Images[0];
            if (image == null) return;
            nint buffer = wl_cursor_image_get_buffer(image);
            if (buffer == 0) return;
            CommitCursor(buffer, (int)image->Width, (int)image->Height, (int)image->HotX, (int)image->HotY);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            DisposeCursor();
            cursorUnavailable = true;
        }
    }

    private void CommitCursor(nint buffer, int width, int height, int hotX, int hotY)
    {
        if (cursorSurface == 0) cursorSurface = New(compositor, 0, Protocol.Surface, wl_proxy_get_version(compositor));
        nint* set = stackalloc nint[4] { (nint)cursorSerial, cursorSurface, hotX, hotY };
        _ = MarshalRequest(pointer, 0, set);
        nint* attach = stackalloc nint[3] { buffer, 0, 0 };
        _ = MarshalRequest(cursorSurface, 1, attach);
        nint* damage = stackalloc nint[4] { 0, 0, width, height };
        _ = MarshalRequest(cursorSurface, 2, damage);
        _ = MarshalRequest(cursorSurface, 6);
    }

    private Cursor* FindCursor(string name, string legacy)
    {
        Cursor* cursor = wl_cursor_theme_get_cursor(cursorTheme, name);
        if (cursor == null || cursor->ImageCount == 0) cursor = wl_cursor_theme_get_cursor(cursorTheme, legacy);
        return cursor != null && cursor->ImageCount > 0 ? cursor : null;
    }

    private void DisposeCursor()
    {
        if (cursorSurface != 0) Destroy(ref cursorSurface);
        if (cursorTheme != 0) { wl_cursor_theme_destroy(cursorTheme); cursorTheme = 0; }
        if (cursorShm != 0) { wl_proxy_destroy(cursorShm); cursorShm = 0; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ShmFormatCallback(nint handle, nint proxy, uint format);
    private static nint ShmFormatAddress => ShmFormatThunk.Address;
    private static class ShmFormatThunk
    {
        private static readonly ShmFormatCallback Handler = ShmFormat;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ShmFormat(nint handle, nint proxy, uint format) { }
    [DllImport(CursorLib)] private static extern nint wl_cursor_theme_load([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int size, nint shm);
    [DllImport(CursorLib)] private static extern void wl_cursor_theme_destroy(nint theme);
    [DllImport(CursorLib)] private static extern Cursor* wl_cursor_theme_get_cursor(nint theme, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(CursorLib)] private static extern nint wl_cursor_image_get_buffer(CursorImage* image);
}
