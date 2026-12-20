using WindEngine.Input;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.OpenBSD;

/// <summary>XIM composition and committed text bridge; the engine continues to own the editor.</summary>
internal sealed unsafe partial class X11TextInput : ITextInputHandler, IAsyncClipboardHandler, IAsyncClipboardReader, IDisposable
{
    private const int MaxCommitBytes = 64 * 1024;
    private const uint ControlMask = 1 << 2, AltMask = 1 << 3, SuperMask = 1 << 6;
    private GCHandle self;
    private readonly X11Clipboard clipboard;
    private nint im, ic;
    private readonly nint display;
    private readonly nuint window;
    private readonly bool xLocale;
    private long retry;
    private bool focused, disposed;
    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight => 0;
    internal int Session { get; private set; }

    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    public event EventHandler<TextCompositionEventArgs> TextComposition;

    internal X11TextInput(nint display, nuint window, X11Clipboard clipboard)
    {
        this.clipboard = clipboard;
        this.display = display;
        this.window = window;
        // Xlib consults libc's locale, which is distinct from .NET's CultureInfo. Only
        // load the environment's character locale when the application left it as C/POSIX.
        string current = Marshal.PtrToStringAnsi(Native.setlocale(2, null)); // OpenBSD LC_CTYPE
        if (current is "C" or "POSIX") Native.setlocale(2, "");
        xLocale = Native.XSupportsLocale() != 0;
        if (!xLocale) return;
        Native.XSetLocaleModifiers("");
        OpenMethod();
    }

    internal void UpdateInputMethod()
    {
        if (!xLocale || disposed || ic != 0 || !Enabled || !focused) return;
        long now = Stopwatch.GetTimestamp();
        if (now < retry) return;
        retry = now + Stopwatch.Frequency * 2;
        CloseHandles();
        OpenMethod();
        if (ic == 0) return;
        Session++;
        spotSent = false;
        UpdateSpot();
        Native.XSetICFocus(ic);
    }

    private void OpenMethod()
    {
        im = Native.XOpenIM(display, 0, 0, 0);
        if (im == 0) return;
        try
        {
            self = GCHandle.Alloc(this);
            Callback callback = new(GCHandle.ToIntPtr(self), ImDestroyedCallback);
            fixed (byte* name = &BclCompat.PinReadOnly("destroyCallback\0"u8))
                if (Native.XSetIMValues(im, name, &callback, 0) != 0) { CloseHandles(); return; }

            if (!OpenContext(window)) { CloseHandles(); return; }
            nint mask = 0;
            fixed (byte* attr = &BclCompat.PinReadOnly("filterEvents\0"u8))
                Native.XGetICValues(ic, attr, &mask, 0);
            X11.XSelectInput(display, window, X11.EventMask | mask);
        }
        catch { CloseHandles(); throw; }
    }

    public string GetClipboardText() => clipboard.LocalText ?? string.Empty;
    public void SetClipboardText(string text) => clipboard.Write(text);
    public Task<string?> TryGetClipboardTextAsync() => clipboard.Read();
    public Task<bool> TrySetClipboardTextAsync(string text) => Task.FromResult(clipboard.Write(text));

    public void StartTextInput(TextInputState state)
    {
        if (disposed || Enabled) return;
        Enabled = true;
        Session++;
        UpdateTextInputState(state);
        if (focused && ic != 0) Native.XSetICFocus(ic);
    }

    public void UpdateTextInputState(TextInputState state)
    {
        if (state == null) return;
        caret = state.CaretRectangle;
        // The editor may explicitly cancel composition (e.g. when selecting with the mouse).
        if (!reportingPreedit && editorWasComposing && !state.IsComposing && preedit.Length > 0)
            ResetNativePreedit();
        editorWasComposing = state.IsComposing;
        UpdateSpot();
    }

    public void StopTextInput()
    {
        if (!Enabled) return;
        Enabled = false;
        Session++;
        if (focused && ic != 0) ResetAndUnfocus();
        ClearPreedit();
        FlushComposition();
        editorWasComposing = false;
        spotSent = false;
    }

    internal void SetFocus(bool value)
    {
        if (focused == value) return;
        focused = value;
        Session++;
        spotSent = false;
        if (!Enabled || ic == 0) return;
        if (value)
        {
            UpdateSpot();
            Native.XSetICFocus(ic);
        }
        else
        {
            ResetAndUnfocus();
            ClearPreedit();
            FlushComposition();
        }
    }

    private void ResetAndUnfocus()
    {
        // Xutf8ResetIC may return pending composition; blur/field switches discard it.
        nint context = ic;
        ResetNativePreedit();
        if (ic == context) Native.XUnsetICFocus(context);
    }

    private void ResetNativePreedit()
    {
        if (ic != 0)
        {
            nint discarded = Native.Xutf8ResetIC(ic);
            if (discarded != 0) X11.XFree(discarded);
        }
        ClearPreedit();
    }

    internal bool Filter(void* ev)
    {
        bool filtered = im != 0 && Native.XFilterEvent(ev, 0) != 0;
        FlushComposition();
        return filtered;
    }

    internal bool FilterKey(ref X11.PointerEvent key)
    {
        if (!Enabled || !focused || ic == 0) return false;
        // XFilterEvent receives a full XEvent union, not a pointer to the smaller XKeyEvent.
        nint* buffer = stackalloc nint[24];
        new Span<nint>(buffer, 24).Clear();
        *(X11.PointerEvent*)buffer = key;
        bool filtered = Filter(buffer);
        key = *(X11.PointerEvent*)buffer;
        return filtered;
    }

    internal string Lookup(X11.PointerEvent* key)
    {
        if (!Enabled || !focused || (key->State & (ControlMask | AltMask | SuperMask)) != 0) return null;
        byte* buffer = stackalloc byte[128];
        if (ic == 0)
        {
            int size = Native.XLookupString(key, buffer, 128, out nuint symbol, 0);
            if (symbol is >= 0x01000100 and <= 0x0110ffff && OpenBSDText.IsScalar((int)(symbol & 0xffffff)))
                return IsPrintable(char.ConvertFromUtf32((int)(symbol & 0xffffff)));
            return size > 0 ? IsPrintable(OpenBSDInterop.Latin1.GetString(new ReadOnlySpan<byte>(buffer, size))) : null;
        }

        int written = Native.Xutf8LookupString(ic, key, buffer, 128, out _, out int status);
        if (status == -1) // XBufferOverflow
        {
            if (written <= 128 || written > MaxCommitBytes || ic == 0) return null;
            var expanded = new byte[written];
            fixed (byte* bytes = expanded)
            {
                written = Native.Xutf8LookupString(ic, key, bytes, expanded.Length, out _, out status);
                return status is 2 or 4 && written > 0 && written <= expanded.Length
                    ? IsPrintable(Encoding.UTF8.GetString(expanded, 0, written)) : null;
            }
        }
        return status is 2 or 4 && written is > 0 and <= 128
            ? IsPrintable(Encoding.UTF8.GetString(new ReadOnlySpan<byte>(buffer, written))) : null;
    }

    private static string IsPrintable(string text)
    {
        foreach (char ch in text)
            if (char.IsControl(ch)) return null; // Return, Tab and shortcuts travel as keyboard events.
        return text;
    }

    internal void Commit(string text, int session)
    {
        if (!Enabled || !focused || Session != session) return;
        ClearPreedit();
        FlushComposition();
        TextInput?.Invoke(this, new(text));
    }

    public void Dispose()
    {
        if (disposed) return;
        StopTextInput();
        disposed = true;
        CloseHandles();
    }

    private void CloseHandles()
    {
        if (ic != 0) Native.XDestroyIC(ic);
        ic = 0;
        if (im != 0) Native.XCloseIM(im);
        im = 0;
        if (fontSet != 0) PreeditNative.XFreeFontSet(display, fontSet);
        fontSet = 0;
        if (self.IsAllocated) self.Free();
    }

    private static readonly nint ImDestroyedCallback = OpenBSDCallbacks.Root(new OpenBSDCallbacks.Callback3_1(OnImDestroyed));

    private static void OnImDestroyed(nint method, nint user, nint args)
    {
        if (GCHandle.FromIntPtr(user).Target is X11TextInput handler)
        {
            handler.ic = 0;
            handler.im = 0;
            handler.Session++;
            handler.ClearPreedit();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Styles { public ushort Count; public nuint* Values; }
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Callback(nint user, nint function)
    {
        public readonly nint User = user;
        public readonly nint Function = function;
    }

    private static class Native
    {
        private const string Lib = "libX11.so";
        [DllImport("libc")] internal static extern nint setlocale(int category, [MarshalAs(UnmanagedType.LPUTF8Str)] string locale);
        [DllImport(Lib)] internal static extern int XSupportsLocale();
        [DllImport(Lib)] internal static extern nint XSetLocaleModifiers([MarshalAs(UnmanagedType.LPUTF8Str)] string modifiers);
        [DllImport(Lib)] internal static extern nint XOpenIM(nint display, nint db, nint resource, nint resourceClass);
        [DllImport(Lib)] internal static extern int XCloseIM(nint im);
        [DllImport(Lib)] internal static extern nint XSetIMValues(nint im, byte* key, Callback* callback, nint end);
        [DllImport(Lib)] internal static extern nint XGetIMValues(nint im, byte* key, Styles** value, nint end);

        [DllImport(Lib)] internal static extern nint XGetICValues(nint ic, byte* name, nint* value, nint end);
        [DllImport(Lib)] internal static extern void XDestroyIC(nint ic);
        [DllImport(Lib)] internal static extern void XSetICFocus(nint ic);
        [DllImport(Lib)] internal static extern void XUnsetICFocus(nint ic);
        [DllImport(Lib)] internal static extern nint Xutf8ResetIC(nint ic);
        [DllImport(Lib)] internal static extern int XFilterEvent(void* ev, nuint window);
        [DllImport(Lib)] internal static extern int Xutf8LookupString(nint ic, X11.PointerEvent* key, byte* value, int bytes, out nuint sym, out int status);
        [DllImport(Lib)] internal static extern int XLookupString(X11.PointerEvent* key, byte* value, int bytes, out nuint sym, nint compose);
    }
}
