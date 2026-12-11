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

    private static readonly nint* KeyboardListener = Listener(
        (nint)(delegate* unmanaged<nint, nint, uint, int, uint, void>)&KeyboardKeymap,
        (nint)(delegate* unmanaged<nint, nint, uint, nint, WlArray*, void>)&KeyboardEnter,
        (nint)(delegate* unmanaged<nint, nint, uint, nint, void>)&KeyboardLeave,
        (nint)(delegate* unmanaged<nint, nint, uint, uint, uint, uint, void>)&KeyboardKey,
        (nint)(delegate* unmanaged<nint, nint, uint, uint, uint, uint, uint, void>)&KeyboardModifiers,
        (nint)(delegate* unmanaged<nint, nint, int, int, void>)&KeyboardRepeatInfo);

    private void ResetKeyboard()
    {
        keyboardFocused = false;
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

    [UnmanagedCallersOnly]
    private static void KeyboardKeymap(nint handle, nint proxy, uint format, int fd, uint size)
    {
        WaylandWindow window = Owner(handle);
        try
        {
            window.nativeInput.ResetKeys();
            window.ClearKeymap();
            if (format != TextKeymap || fd < 0 || size < 2 || size > MaximumKeymapBytes || window.xkbMissing) return;
            if (window.xkbContext == 0) window.xkbContext = xkb_context_new(0);
            if (window.xkbContext == 0) return;
            // Read the fd without mapping it: a short/truncated file cannot fault with SIGBUS.
            byte[] bytes = new byte[size];
            fixed (byte* data = bytes)
            {
                int read = 0;
                while (read < bytes.Length)
                {
                    nint count = pread(fd, data + read, (nuint)(bytes.Length - read), read);
                    if (count < 0 && Marshal.GetLastPInvokeError() == Interrupted) continue;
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

    [UnmanagedCallersOnly]
    private static void KeyboardEnter(nint handle, nint proxy, uint serial, nint target, WlArray* pressed)
    {
        WaylandWindow window = Owner(handle);
        window.ResetKeyboard();
        window.keyboardFocused = target == window.surface && (window.seatCapabilities & SeatKeyboard) != 0;
        if (!window.keyboardFocused || pressed == null || pressed->Size > 4096) return;
        for (nuint i = 0; i < pressed->Size / sizeof(uint); i++)
            window.UpdateKey(pressed->Data[i], true);
    }

    [UnmanagedCallersOnly]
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

    [UnmanagedCallersOnly]
    private static void KeyboardKey(nint handle, nint proxy, uint serial, uint time, uint code, uint state)
    {
        WaylandWindow window = Owner(handle);
        if (!window.keyboardFocused || state > 1) return;
        window.clipboardSerial = serial;
        window.UpdateKey(code, state == 1);
        if (state == 1) window.QueueKeyboardText(code);
    }

    [UnmanagedCallersOnly]
    private static void KeyboardModifiers(nint handle, nint proxy, uint serial, uint depressed, uint latched, uint locked, uint group)
    {
        WaylandWindow window = Owner(handle);
        if (window.xkbState != 0) _ = xkb_state_update_mask(window.xkbState, depressed, latched, locked, 0, 0, group);
    }

    [UnmanagedCallersOnly]
    private static void KeyboardRepeatInfo(nint handle, nint proxy, int rate, int delay)
    {
        // Physical key snapshots have no auto-repeat edges. Text repetition belongs to the text-input service.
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
                key = LinuxKeySymbols.Map(symbols[0]);
            if (key == KeyCode.Unknown) key = LinuxKeySymbols.Map(xkb_state_key_get_one_sym(xkbState, code));
        }
        nativeInput.Key(evdevKey, key, pressed);
    }

    private void QueueKeyboardText(uint evdevKey)
    {
        const uint effective = 1 << 3;
        if (xkbState == 0 || evdevKey > 0xFFFF ||
            xkb_state_mod_name_is_active(xkbState, "Control", effective) > 0 ||
            xkb_state_mod_name_is_active(xkbState, "Mod1", effective) > 0 ||
            xkb_state_mod_name_is_active(xkbState, "Mod4", effective) > 0) return;
        byte* bytes = stackalloc byte[32];
        int count = xkb_state_key_get_utf8(xkbState, evdevKey + 8, bytes, 32);
        if (count <= 0 || count >= 32) return;
        string text = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(bytes, count));
        if (text.Any(char.IsControl) || imeHasPreedit) return;
        uint seen = imeSequence;
        nativeInput.QueueText(text, textInput == 0 ? null : () => seen == imeSequence);
    }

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
