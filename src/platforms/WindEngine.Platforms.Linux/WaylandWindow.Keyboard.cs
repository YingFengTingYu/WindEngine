using WindEngine.Input;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private const string Xkb = "libxkbcommon.so.0";
    private const uint TextKeymap = 1;
    private const uint MaximumKeymapBytes = 16 * 1024 * 1024;
    private nint keyboard, xkbContext, xkbKeymap, xkbState;
    private bool keyboardFocused, xkbMissing;
    private nint composeTable, composeState;
    private int repeatRate, repeatDelay;
    private uint? repeatKey;
    private long repeatAt;

    private static readonly nint* KeyboardListener = Listener(
        KeyboardKeymapAddress,
        KeyboardEnterAddress,
        KeyboardLeaveAddress,
        KeyboardKeyAddress,
        KeyboardModifiersAddress,
        KeyboardRepeatInfoAddress);

    private void ResetKeyboard()
    {
        keyboardFocused = false;
        repeatKey = null;
        if (composeState != 0) xkb_compose_state_reset(composeState);
        nativeInput?.ResetKeys();
    }

    private void DisposeKeyboard()
    {
        if (keyboard != 0)
        {
            ResetKeyboard();
            ReleaseDevice(keyboard, 0, 3);
            keyboard = 0;
        }
        ClearKeymap();
        if (composeState != 0) { xkb_compose_state_unref(composeState); composeState = 0; }
        if (composeTable != 0) { xkb_compose_table_unref(composeTable); composeTable = 0; }
        if (xkbContext != 0)
        {
            xkb_context_unref(xkbContext);
            xkbContext = 0;
        }
    }

    private void ClearKeymap()
    {
        if (xkbState != 0) { xkb_state_unref(xkbState); xkbState = 0; }
        if (xkbKeymap != 0) { xkb_keymap_unref(xkbKeymap); xkbKeymap = 0; }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardKeymapCallback(nint handle, nint proxy, uint format, int fd, uint size);
    private static nint KeyboardKeymapAddress => KeyboardKeymapThunk.Address;
    private static class KeyboardKeymapThunk
    {
        private static readonly KeyboardKeymapCallback Handler = KeyboardKeymap;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardKeymap(nint handle, nint proxy, uint format, int fd, uint size)
    {
        WaylandWindow window = Owner(handle);
        try
        {
            window.nativeInput.ResetKeys();
            window.repeatKey = null;
            if (window.composeState != 0) xkb_compose_state_reset(window.composeState);
            window.ClearKeymap();
            if (format != TextKeymap || fd < 0 || size < 2 || size > MaximumKeymapBytes || window.xkbMissing) return;
            if (window.xkbContext == 0) window.xkbContext = xkb_context_new(0);
            if (window.xkbContext == 0) return;
            window.EnsureCompose();
            // Read the fd without mapping it: a short/truncated file cannot fault with SIGBUS.
            byte[] bytes = new byte[size];
            fixed (byte* data = bytes)
            {
                int read = 0;
                while (read < bytes.Length)
                {
                    nint count = pread(fd, data + read, (nuint)(bytes.Length - read), read);
                    if (count < 0 && Marshal.GetLastWin32Error() == Interrupted) continue;
                    if (count <= 0) return;
                    read += (int)count;
                }
                if (data[size - 1] != 0) return;
                window.xkbKeymap = xkb_keymap_new_from_buffer(window.xkbContext, (nint)data, size - 1, 1, 0);
                if (window.xkbKeymap != 0) window.xkbState = xkb_state_new(window.xkbKeymap);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            window.xkbMissing = true;
            window.ClearKeymap();
        }
        finally { if (fd >= 0) _ = close(fd); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardEnterCallback(nint handle, nint proxy, uint serial, nint target, WlArray* pressed);
    private static nint KeyboardEnterAddress => KeyboardEnterThunk.Address;
    private static class KeyboardEnterThunk
    {
        private static readonly KeyboardEnterCallback Handler = KeyboardEnter;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardEnter(nint handle, nint proxy, uint serial, nint target, WlArray* pressed)
    {
        WaylandWindow window = Owner(handle);
        window.ResetKeyboard();
        window.keyboardFocused = target == window.surface && (window.seatCapabilities & SeatKeyboard) != 0;
        if (!window.keyboardFocused || pressed == null || pressed->Size > 4096) return;
        for (nuint i = 0; i < pressed->Size / sizeof(uint); i++)
            window.UpdateKey(pressed->Data[i], true);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardLeaveCallback(nint handle, nint proxy, uint serial, nint target);
    private static nint KeyboardLeaveAddress => KeyboardLeaveThunk.Address;
    private static class KeyboardLeaveThunk
    {
        private static readonly KeyboardLeaveCallback Handler = KeyboardLeave;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardLeave(nint handle, nint proxy, uint serial, nint target)
    {
        WaylandWindow window = Owner(handle);
        if (target == window.surface)
        {
            window.ResetKeyboard();
            window.clipboardSerial = null;
            window.ForgetSelection();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardKeyCallback(nint handle, nint proxy, uint serial, uint time, uint code, uint state);
    private static nint KeyboardKeyAddress => KeyboardKeyThunk.Address;
    private static class KeyboardKeyThunk
    {
        private static readonly KeyboardKeyCallback Handler = KeyboardKey;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardKey(nint handle, nint proxy, uint serial, uint time, uint code, uint state)
    {
        WaylandWindow window = Owner(handle);
        if (!window.keyboardFocused || state > 1) return;
        window.clipboardSerial = serial;
        window.UpdateKey(code, state == 1);
        if (state == 0)
        {
            if (window.repeatKey == code) window.repeatKey = null;
            return;
        }
        if (!window.QueueKeyboardText(code, true)) return;
        if (window.repeatRate > 0 && window.xkbKeymap != 0 && xkb_keymap_key_repeats(window.xkbKeymap, code + 8) != 0)
        {
            window.repeatKey = code;
            window.repeatAt = Stopwatch.GetTimestamp() + window.repeatDelay * Stopwatch.Frequency / 1000;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardModifiersCallback(nint handle, nint proxy, uint serial, uint depressed, uint latched, uint locked, uint group);
    private static nint KeyboardModifiersAddress => KeyboardModifiersThunk.Address;
    private static class KeyboardModifiersThunk
    {
        private static readonly KeyboardModifiersCallback Handler = KeyboardModifiers;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardModifiers(nint handle, nint proxy, uint serial, uint depressed, uint latched, uint locked, uint group)
    {
        WaylandWindow window = Owner(handle);
        if (window.xkbState != 0) _ = xkb_state_update_mask(window.xkbState, depressed, latched, locked, 0, 0, group);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void KeyboardRepeatInfoCallback(nint handle, nint proxy, int rate, int delay);
    private static nint KeyboardRepeatInfoAddress => KeyboardRepeatInfoThunk.Address;
    private static class KeyboardRepeatInfoThunk
    {
        private static readonly KeyboardRepeatInfoCallback Handler = KeyboardRepeatInfo;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void KeyboardRepeatInfo(nint handle, nint proxy, int rate, int delay)
    {
        var window = Owner(handle);
        window.repeatRate = Math.Clamp(rate, 0, 1000);
        window.repeatDelay = Math.Clamp(delay, 0, 10000);
        window.repeatKey = null;
    }

    private void UpdateKey(uint evdevKey, bool pressed)
    {
        if (evdevKey > 0xFFFF) return;
        KeyCode key = KeyCode.Unknown;
        if (pressed && xkbState != 0)
        {
            const uint xkbOffset = 8;
            uint code = evdevKey + xkbOffset;
            uint layout = xkb_state_key_get_layout(xkbState, code);
            if (layout != uint.MaxValue &&
                xkb_keymap_key_get_syms_by_level(xkbKeymap, code, layout, 0, out uint* symbols) > 0)
            {
                uint symbol = symbols[0];
                key = LinuxKeySymbols.Map(LinuxKeySymbols.IsKeypad(symbol) ? xkb_state_key_get_one_sym(xkbState, code) : symbol);
            }
            if (key == KeyCode.Unknown) key = LinuxKeySymbols.Map(xkb_state_key_get_one_sym(xkbState, code));
        }
        nativeInput.Key(evdevKey, key, pressed);
    }

    private void PumpKeyboardRepeat()
    {
        if (!keyboardFocused || repeatRate == 0 || repeatKey is not { } key) return;
        long now = Stopwatch.GetTimestamp();
        if (now < repeatAt) return;
        long interval = Math.Max(1, Stopwatch.Frequency / repeatRate);
        for (int i = 0; i < 4 && now >= repeatAt; i++, repeatAt += interval)
            _ = QueueKeyboardText(key, false);
        if (repeatAt <= now) repeatAt = now + interval;
    }

    private void EnsureCompose()
    {
        if (composeState != 0 || composeTable != 0) return;
        string locale = Environment.GetEnvironmentVariable("LC_ALL");
        if (string.IsNullOrWhiteSpace(locale)) locale = Environment.GetEnvironmentVariable("LC_CTYPE");
        if (string.IsNullOrWhiteSpace(locale)) locale = Environment.GetEnvironmentVariable("LANG");
        try
        {
            composeTable = xkb_compose_table_new_from_locale(xkbContext, locale ?? "C.UTF-8", 0);
            if (composeTable == 0 && locale != "C.UTF-8") composeTable = xkb_compose_table_new_from_locale(xkbContext, "C.UTF-8", 0);
            if (composeTable != 0) composeState = xkb_compose_state_new(composeTable, 0);
        }
        catch (EntryPointNotFoundException) { } // Compose is optional; plain XKB text remains usable.
    }

    private bool QueueKeyboardText(uint evdevKey, bool useCompose)
    {
        const uint effective = 1 << 3;
        if (xkbState == 0 || evdevKey > 0xFFFF || imeHasPreedit ||
            xkb_state_mod_name_is_active(xkbState, "Control", effective) > 0 ||
            xkb_state_mod_name_is_active(xkbState, "Mod1", effective) > 0 ||
            xkb_state_mod_name_is_active(xkbState, "Mod4", effective) > 0) return false;
        byte* bytes = stackalloc byte[64];
        int count;
        bool composed = false;
        if (useCompose && composeState != 0 &&
            xkb_compose_state_feed(composeState, xkb_state_key_get_one_sym(xkbState, evdevKey + 8)) == 1)
        {
            switch (xkb_compose_state_get_status(composeState))
            {
                case 1: return false; // COMPOSING
                case 2:
                    count = xkb_compose_state_get_utf8(composeState, bytes, 64);
                    xkb_compose_state_reset(composeState);
                    composed = true;
                    goto Send;
                case 3:
                    xkb_compose_state_reset(composeState);
                    return false;
            }
        }
        count = xkb_state_key_get_utf8(xkbState, evdevKey + 8, bytes, 64);
    Send:
        if (count <= 0 || count >= 64) return false;
        string text = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(bytes, count));
        if (text.Any(char.IsControl)) return false;
        uint seen = imeSequence;
        nativeInput.QueueText(text, textInput == 0 ? null : () => seen == imeSequence);
        return !composed;
    }

    [DllImport(Xkb)] private static extern nint xkb_compose_table_new_from_locale(nint context,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string locale, uint flags);
    [DllImport(Xkb)] private static extern void xkb_compose_table_unref(nint table);
    [DllImport(Xkb)] private static extern nint xkb_compose_state_new(nint table, uint flags);
    [DllImport(Xkb)] private static extern void xkb_compose_state_unref(nint state);
    [DllImport(Xkb)] private static extern void xkb_compose_state_reset(nint state);
    [DllImport(Xkb)] private static extern int xkb_compose_state_feed(nint state, uint sym);
    [DllImport(Xkb)] private static extern int xkb_compose_state_get_status(nint state);
    [DllImport(Xkb)] private static extern int xkb_compose_state_get_utf8(nint state, byte* bytes, nuint size);
    [DllImport(Xkb)] private static extern int xkb_keymap_key_repeats(nint keymap, uint code);

    [DllImport(Xkb)] private static extern int xkb_state_mod_name_is_active(nint state,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, uint type);
    [DllImport(Xkb)] private static extern int xkb_state_key_get_utf8(nint state, uint code, byte* bytes, nuint size);
    [DllImport(Xkb)] private static extern nint xkb_context_new(uint flags);
    [DllImport(Xkb)] private static extern void xkb_context_unref(nint context);
    [DllImport(Xkb)] private static extern nint xkb_keymap_new_from_buffer(nint context, nint text, nuint length, uint format, uint flags);
    [DllImport(Xkb)] private static extern void xkb_keymap_unref(nint keymap);
    [DllImport(Xkb)] private static extern nint xkb_state_new(nint keymap);
    [DllImport(Xkb)] private static extern void xkb_state_unref(nint state);
    [DllImport(Xkb)] private static extern uint xkb_state_update_mask(nint state, uint depressed, uint latched, uint locked,
        uint depressedLayout, uint latchedLayout, uint lockedLayout);
    [DllImport(Xkb)] private static extern uint xkb_state_key_get_layout(nint state, uint code);
    [DllImport(Xkb)] private static extern uint xkb_state_key_get_one_sym(nint state, uint code);
    [DllImport(Xkb)] private static extern int xkb_keymap_key_get_syms_by_level(nint keymap, uint code, uint layout, uint level, out uint* symbols);
    [DllImport("libc", SetLastError = true)] private static extern nint pread(int fd, byte* buffer, nuint count, nint offset);
    [DllImport("libc")] private static extern int close(int fd);
}
