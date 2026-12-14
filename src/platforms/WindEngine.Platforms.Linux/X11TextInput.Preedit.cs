using WindEngine.Input;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class X11TextInput
{
    private static readonly nuint[] PreferredInputStyles = [0x402, 0x802, 0x404, 0x804, 0x408, 0x808, 0x810, 0x410];

    private const nuint PreeditCallbacks = 0x002, PreeditPosition = 0x004;
    private const int MaxPreeditCharacters = 4096;
    private nint fontSet;
    private bool positionStyle, callbacksStyle, spotSent, reportingPreedit, editorWasComposing;
    private bool compositionDirty, preeditPublished;
    private string preedit = "";
    private int preeditCaret;
    private TextInputRectangle caret;
    private NativePoint sentSpot;

    private bool OpenContext(nuint window)
    {
        Styles* styles = null;
        fixed (byte* name = &BclCompat.PinReadOnly("queryInputStyle\0"u8))
            if (Native.XGetIMValues(im, name, &styles, 0) != 0 || styles == null) return false;
        try
        {
            // An IM supports only the styles it advertises. Callback and position are
            // alternatives: the former paints in WindEngine, the latter in the IM.
            foreach (nuint preferred in PreferredInputStyles)
            {
                if (new ReadOnlySpan<nuint>(styles->Values, styles->Count).IndexOf(preferred) < 0) continue;
                bool callbacks = (preferred & PreeditCallbacks) != 0;
                bool position = (preferred & PreeditPosition) != 0;
                ic = callbacks ? MakeCallbacks(window, preferred) :
                    position ? MakePosition(window, preferred) : CreateStyled(window, preferred, 0);
                if (ic == 0) continue;
                callbacksStyle = callbacks;
                positionStyle = position;
                return true;
            }
            return false;
        }
        finally { X11.XFree((nint)styles); }
    }

    private nint CreateStyled(nuint window, nuint style, nint attributes)
    {
        try
        {
            fixed (byte* key = &BclCompat.PinReadOnly("inputStyle\0"u8), client = &BclCompat.PinReadOnly("clientWindow\0"u8),
                         focus = &BclCompat.PinReadOnly("focusWindow\0"u8), preeditName = &BclCompat.PinReadOnly("preeditAttributes\0"u8))
                return PreeditNative.XCreateIC(im, key, style, client, window, focus, window,
                    attributes != 0 ? preeditName : null, attributes, 0);
        }
        finally { if (attributes != 0) X11.XFree(attributes); }
    }

    private nint MakeCallbacks(nuint window, nuint style)
    {
        nint handle = GCHandle.ToIntPtr(self);
        var start = new PreeditCallback(handle, OnPreeditStartAddress);
        var done = new PreeditCallback(handle, OnPreeditDoneAddress);
        var draw = new PreeditCallback(handle, OnPreeditDrawAddress);
        var move = new PreeditCallback(handle, OnPreeditCaretAddress);
        fixed (byte* s = &BclCompat.PinReadOnly("preeditStartCallback\0"u8), e = &BclCompat.PinReadOnly("preeditDoneCallback\0"u8),
                     d = &BclCompat.PinReadOnly("preeditDrawCallback\0"u8), c = &BclCompat.PinReadOnly("preeditCaretCallback\0"u8))
        {
            nint list = PreeditNative.ListCallbacks(0, s, &start, e, &done, d, &draw, c, &move, 0);
            // The nested list retains pointers; consume it before these stack values expire.
            return list == 0 ? 0 : CreateStyled(window, style, list);
        }
    }

    private nint MakePosition(nuint window, nuint style)
    {
        if (fontSet == 0)
        {
            fontSet = PreeditNative.XCreateFontSet(display, "fixed", out nint missing, out _, out _);
            if (missing != 0) PreeditNative.XFreeStringList(missing);
            if (fontSet == 0) return 0;
        }
        NativePoint spot = ToSpot(caret);
        fixed (byte* font = &BclCompat.PinReadOnly("fontSet\0"u8), name = &BclCompat.PinReadOnly("spotLocation\0"u8))
        {
            nint list = PreeditNative.ListPosition(0, font, fontSet, name, &spot, 0);
            return list == 0 ? 0 : CreateStyled(window, style, list);
        }
    }

    private void UpdateSpot()
    {
        if (ic == 0 || !Enabled || !focused || !(callbacksStyle || positionStyle)) return;
        NativePoint spot = ToSpot(caret);
        if (spotSent && sentSpot == spot) return;
        sentSpot = spot;
        spotSent = true;
        // Some IMs accept spotLocation also with callbacks. An IM rejecting it
        // still provides inline preedit; it controls its own candidate layout.
        fixed (byte* name = &BclCompat.PinReadOnly("spotLocation\0"u8), preeditName = &BclCompat.PinReadOnly("preeditAttributes\0"u8))
        {
            nint list = PreeditNative.ListSpot(0, name, &spot, 0);
            if (list == 0) return;
            try { PreeditNative.XSetICValues(ic, preeditName, list, 0); }
            finally { X11.XFree(list); }
        }
    }

    private static NativePoint ToSpot(TextInputRectangle rect) => new(
        (short)Math.Clamp(rect.X, short.MinValue, short.MaxValue),
        (short)Math.Clamp((long)rect.Y + rect.Height, short.MinValue, short.MaxValue));

    internal void FlushComposition()
    {
        if (!compositionDirty || reportingPreedit) return;
        compositionDirty = false;
        bool show = Enabled && focused && preedit.Length > 0;
        if (!show && !preeditPublished) return;
        preeditPublished = show;
        reportingPreedit = true;
        try
        {
            TextComposition?.Invoke(this, show ? new(preedit, ScalarOffset(preedit, preeditCaret), 0)
                : new(string.Empty, 0, 0));
        }
        finally { reportingPreedit = false; }
    }

    private void ClearPreedit()
    {
        preedit = "";
        preeditCaret = 0;
        compositionDirty = preeditPublished;
    }

    private static int ScalarOffset(string text, int scalars)
    {
        int offset = 0;
        for (int i = 0; i < scalars && offset < text.Length; i++)
            offset += char.IsSurrogatePair(text, offset) ? 2 : 1;
        return offset;
    }

    private static int CountScalars(ReadOnlySpan<char> value) => LinuxText.CountScalars(value);

    private void ApplyDraw(PreeditDraw draw)
    {
        if (!Enabled || !focused || draw.First < 0 || draw.Length < 0) return;
        int start = ScalarOffset(preedit, draw.First);
        int end = ScalarOffset(preedit, (int)Math.Min((long)draw.First + draw.Length, int.MaxValue));
        string change = Decode(draw.Text);
        preedit = BclCompat.Concat(preedit.AsSpan(0, start), change, preedit.AsSpan(end));
        int maximum = ScalarOffset(preedit, MaxPreeditCharacters);
        if (preedit.Length > maximum) preedit = preedit[..maximum];
        preeditCaret = Math.Clamp(draw.Caret, 0, CountScalars(preedit));
        compositionDirty = true;
    }

    private static string Decode(PreeditText* text)
    {
        if (text == null || text->String == null || text->Length == 0) return "";
        int size = Math.Min((int)text->Length, MaxPreeditCharacters);
        uint* data = text->String;
        Span<uint> converted = stackalloc uint[size];
        if (text->Wide == 0)
        {
            // The Xlib multibyte string is in LC_CTYPE, not necessarily UTF-8.
            fixed (uint* value = converted)
            {
                nuint count = PreeditNative.mbstowcs(value, (byte*)data, (nuint)size);
                if (count > (nuint)size) return "";
                size = (int)count;
            }
        }
        ReadOnlySpan<uint> chars = text->Wide != 0 ? new(data, size) : converted[..size];
        var builder = new StringBuilder(size);
        for (int i = 0; i < chars.Length; i++)
        {
            uint cp = BclCompat.ReadAt(chars, i);
            if (cp == 0) break;
            if (cp <= 0x10ffff && LinuxText.IsScalar((int)cp)) builder.Append(char.ConvertFromUtf32((int)cp));
        }
        return builder.ToString();
    }

    private void MoveCaret(CaretMove* move)
    {
        int last = CountScalars(preedit);
        int requested = move->Direction switch
        {
            0 => preeditCaret + 1, 1 => preeditCaret - 1, // ForwardChar, BackwardChar
            8 => 0, 9 => last, // LineStart, LineEnd (XIM preedit is normally one line)
            10 => move->Position, // AbsolutePosition
            _ => preeditCaret
        };
        move->Position = preeditCaret = Math.Clamp(requested, 0, last);
        compositionDirty = true;
    }

    private static X11TextInput Target(nint user) => GCHandle.FromIntPtr(user).Target as X11TextInput;

    // Callbacks collect a snapshot only. Notifying the engine from inside Xlib
    // could call XSetICValues back into the IM before this callback has returned.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int OnPreeditStartCallback(nint _, nint user, nint data);
    private static readonly OnPreeditStartCallback OnPreeditStartHandler = OnPreeditStart;
    private static readonly nint OnPreeditStartAddress = Marshal.GetFunctionPointerForDelegate(OnPreeditStartHandler);
    private static int OnPreeditStart(nint _, nint user, nint data)
    {
        Target(user)?.ClearPreedit();
        return MaxPreeditCharacters;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OnPreeditDoneCallback(nint _, nint user, nint data);
    private static readonly OnPreeditDoneCallback OnPreeditDoneHandler = OnPreeditDone;
    private static readonly nint OnPreeditDoneAddress = Marshal.GetFunctionPointerForDelegate(OnPreeditDoneHandler);
    private static void OnPreeditDone(nint _, nint user, nint data) => Target(user)?.ClearPreedit();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OnPreeditDrawCallback(nint _, nint user, PreeditDraw* draw);
    private static readonly OnPreeditDrawCallback OnPreeditDrawHandler = OnPreeditDraw;
    private static readonly nint OnPreeditDrawAddress = Marshal.GetFunctionPointerForDelegate(OnPreeditDrawHandler);
    private static void OnPreeditDraw(nint _, nint user, PreeditDraw* draw)
    {
        if (draw != null) Target(user)?.ApplyDraw(*draw);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void OnPreeditCaretCallback(nint _, nint user, CaretMove* move);
    private static readonly OnPreeditCaretCallback OnPreeditCaretHandler = OnPreeditCaret;
    private static readonly nint OnPreeditCaretAddress = Marshal.GetFunctionPointerForDelegate(OnPreeditCaretHandler);
    private static void OnPreeditCaret(nint _, nint user, CaretMove* move)
    {
        if (move != null) Target(user)?.MoveCaret(move);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(short X, short Y);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PreeditCallback(nint User, nint Callback);
    [StructLayout(LayoutKind.Sequential)]
    private struct PreeditText { public ushort Length; public nuint* Feedback; public int Wide; public uint* String; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PreeditDraw { public int Caret, First, Length; public PreeditText* Text; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CaretMove { public int Position, Direction, Style; }

    private static class PreeditNative
    {
        private const string Lib = "libX11.so.6";
        [DllImport("libc")] internal static extern nuint mbstowcs(uint* destination, byte* source, nuint count);
        [DllImport(Lib)] internal static extern nint XCreateIC(nint im, byte* styleKey, nuint style, byte* clientKey, nuint client,
            byte* focusKey, nuint focus, byte* attrKey, nint attributes, nint end);
        [DllImport(Lib)] internal static extern nint XSetICValues(nint ic, byte* name, nint values, nint end);
        [DllImport(Lib, EntryPoint = "XVaCreateNestedList")] internal static extern nint ListCallbacks(int unused, byte* start, PreeditCallback* a,
            byte* done, PreeditCallback* b, byte* draw, PreeditCallback* c, byte* move, PreeditCallback* d, nint end);
        [DllImport(Lib, EntryPoint = "XVaCreateNestedList")] internal static extern nint ListPosition(int unused, byte* font, nint fontSet,
            byte* spot, NativePoint* value, nint end);
        [DllImport(Lib, EntryPoint = "XVaCreateNestedList")] internal static extern nint ListSpot(int unused, byte* spot, NativePoint* value, nint end);
        [DllImport(Lib)] internal static extern nint XCreateFontSet(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string fonts,
            out nint missing, out int count, out nint fallback);
        [DllImport(Lib)] internal static extern void XFreeStringList(nint strings);
        [DllImport(Lib)] internal static extern void XFreeFontSet(nint display, nint fontSet);
    }
}
