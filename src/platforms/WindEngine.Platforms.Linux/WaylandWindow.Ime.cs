using WindEngine.Input;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.Linux;

internal sealed unsafe partial class WaylandWindow
{
    private readonly record struct ImeSnapshot(string Surrounding, int Cursor, int Anchor, uint Hints,
        uint Purpose, TextInputRectangle Caret);
    private uint imeManagerName, imeCommitSerial, imeEnabledAt, imeSequence;
    private nint imeManager, textInput;
    private bool imeFocused, imeHasPreedit, imeCanSync = true;
    private int? imeEditorSession;
    private ImeSnapshot? imeLastSnapshot;
    private TextInputState imeLastEditorState, imeProtocolEditorState;
    private int imeLastEditorScale;
    private string imePendingPreedit, imePendingCommit;
    private int imePendingCursorStart, imePendingCursorEnd;
    private uint imeDeleteBefore, imeDeleteAfter;

    private static readonly nint* TextInputListener = Listener(
        ImeEnterAddress,
        ImeLeaveAddress,
        ImePreeditAddress,
        ImeCommitAddress,
        ImeDeleteAddress,
        ImeDoneAddress);

    private void RefreshIme()
    {
        if (nativeInput == null) return;
        if (imeManager == 0 && imeManagerName != 0)
            imeManager = Bind(imeManagerName, Protocol.TextInputManager, 1);
        else if (imeManager != 0 && imeManagerName == 0) DisposeImeManager();
        if (textInput == 0 && imeManager != 0 && seat != 0)
        {
            textInput = New(imeManager, 1, Protocol.TextInput, 1, seat);
            Listen(textInput, TextInputListener);
        }

        if (!imeFocused) return;
        var state = nativeInput.EditorState;
        if (state == null)
        {
            if (!imeEditorSession.HasValue) return;
            _ = MarshalRequest(textInput, 2);
            CommitImeState();
            ClearImeEditor();
            return;
        }
        bool secureChanged = imeLastSnapshot is { } previous && (previous.Purpose == 8) != state.IsSecure;
        bool start = imeEditorSession != nativeInput.TextSession || secureChanged;
        if (!start && (!imeCanSync || ReferenceEquals(imeLastEditorState, state) && imeLastEditorScale == EffectiveScaleUnits)) return;
        var snapshot = Snapshot(state, EffectiveScaleUnits);
        // Unavailable surrounding must clear any previously published context.
        if (snapshot.Surrounding == null && imeLastSnapshot?.Surrounding != null) start = true;
        if (start)
        {
            _ = MarshalRequest(textInput, 1);
            imeEditorSession = nativeInput.TextSession;
            imeEnabledAt = unchecked(imeCommitSerial + 1);
            imePendingPreedit = imePendingCommit = null;
            imeDeleteBefore = imeDeleteAfter = 0;
            imeHasPreedit = false;
            imeCanSync = true;
        }
        else if (imeLastSnapshot == snapshot)
        {
            imeLastEditorState = state;
            imeLastEditorScale = EffectiveScaleUnits;
            return;
        }
        if (snapshot.Surrounding != null)
        {
            nint text = Marshal.StringToCoTaskMemUTF8(snapshot.Surrounding);
            try
            {
                nint* surrounding = stackalloc nint[3] { text, snapshot.Cursor, snapshot.Anchor };
                _ = MarshalRequest(textInput, 3, surrounding);
            }
            finally { Marshal.FreeCoTaskMem(text); }
        }
        if (!ReferenceEquals(imeProtocolEditorState, state) && !start &&
            (imeLastSnapshot?.Surrounding != snapshot.Surrounding ||
             imeLastSnapshot?.Cursor != snapshot.Cursor || imeLastSnapshot?.Anchor != snapshot.Anchor))
        {
            nint cause = 1; // The editor, not the input method, changed the document.
            _ = MarshalRequest(textInput, 4, &cause);
        }
        imeProtocolEditorState = null;
        nint* content = stackalloc nint[2] { (nint)snapshot.Hints, (nint)snapshot.Purpose };
        _ = MarshalRequest(textInput, 5, content);
        var caret = snapshot.Caret;
        nint* rectangle = stackalloc nint[4] { caret.X, caret.Y, Math.Max(1, caret.Width), Math.Max(1, caret.Height) };
        _ = MarshalRequest(textInput, 6, rectangle);
        CommitImeState();
        imeLastSnapshot = snapshot;
        imeLastEditorState = state;
        imeLastEditorScale = EffectiveScaleUnits;
    }

    private void CommitImeState()
    {
        _ = MarshalRequest(textInput, 7);
        imeCommitSerial++;
    }

    private static ImeSnapshot Snapshot(TextInputState state, int scale)
    {
        var pixels = state.CaretRectangle;
        double ratio = ScaleUnits / (double)scale;
        var caret = new TextInputRectangle((int)(pixels.X * ratio), (int)(pixels.Y * ratio),
            (int)Math.Ceiling(pixels.Width * ratio), (int)Math.Ceiling(pixels.Height * ratio));
        uint hints = state.Multiline ? 0x200u : 0;
        if (state.IsSecure) return new(null, 0, 0, hints | 0xc0, 8, caret);

        string text = state.Text;
        int lower = state.SelectionStart, upper = state.SelectionEnd;
        int budget = 4000 - Encoding.UTF8.GetByteCount(text.AsSpan(lower, upper - lower));
        if (budget < 0) return new(null, 0, 0, hints, 0, caret);
        int start = lower, end = upper;
        while (budget > 0)
        {
            bool changed = false;
            if (start > 0)
            {
                int candidate = PreviousScalar(text, start);
                int bytes = Encoding.UTF8.GetByteCount(text.AsSpan(candidate, start - candidate));
                if (bytes <= budget) { start = candidate; budget -= bytes; changed = true; }
            }
            if (end < text.Length)
            {
                int candidate = NextScalar(text, end);
                int bytes = Encoding.UTF8.GetByteCount(text.AsSpan(end, candidate - end));
                if (bytes <= budget) { end = candidate; budget -= bytes; changed = true; }
            }
            if (!changed) break;
        }
        ReadOnlySpan<char> slice = text.AsSpan(start, end - start);
        if (slice.IndexOf('\0') >= 0) return new(null, 0, 0, hints, 0, caret);
        return new(slice.ToString(), Encoding.UTF8.GetByteCount(text.AsSpan(start, state.SelectionCaret - start)),
            Encoding.UTF8.GetByteCount(text.AsSpan(start, state.SelectionAnchor - start)), hints, 0, caret);
    }

    private static int PreviousScalar(string value, int index) => TextInputState.NormalizeUtf16Index(value, index - 1);
    private static int NextScalar(string value, int index) =>
        index + (index + 1 < value.Length && char.IsSurrogatePair(value[index], value[index + 1]) ? 2 : 1);

    private static int MoveUtf8(string value, int start, uint bytes, bool backward)
    {
        while (bytes > 0 && (backward ? start > 0 : start < value.Length))
        {
            int next = backward ? PreviousScalar(value, start) : NextScalar(value, start);
            uint cost = (uint)Encoding.UTF8.GetByteCount(value.AsSpan(Math.Min(start, next), Math.Abs(next - start)));
            if (cost > bytes) break;
            bytes -= cost;
            start = next;
        }
        return start;
    }

    private void DisposeImeManager()
    {
        DisposeIme();
        if (imeManager != 0) Destroy(ref imeManager);
    }

    private void DisposeIme()
    {
        if (textInput != 0) Destroy(ref textInput);
        ExitImeFocus();
        imeCommitSerial = 0;
    }

    private void ExitImeFocus()
    {
        imeFocused = false;
        if (imeHasPreedit && imeEditorSession is int session)
            nativeInput.QueueIme(() =>
            {
                if (session == nativeInput.TextSession) nativeInput.ComposeText(string.Empty, 0, 0);
            });
        ClearImeEditor();
    }

    private void ClearImeEditor()
    {
        imeEditorSession = null;
        imeLastSnapshot = null;
        imeLastEditorState = imeProtocolEditorState = null;
        imeCanSync = true;
        imeHasPreedit = false;
        imePendingPreedit = imePendingCommit = null;
        imeDeleteBefore = imeDeleteAfter = 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImeEnterCallback(nint handle, nint proxy, nint target);
    private static nint ImeEnterAddress => ImeEnterThunk.Address;
    private static class ImeEnterThunk
    {
        private static readonly ImeEnterCallback Handler = ImeEnter;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImeEnter(nint handle, nint proxy, nint target)
    {
        var owner = Owner(handle);
        owner.ExitImeFocus();
        owner.imeFocused = target == owner.surface;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImeLeaveCallback(nint handle, nint proxy, nint target);
    private static nint ImeLeaveAddress => ImeLeaveThunk.Address;
    private static class ImeLeaveThunk
    {
        private static readonly ImeLeaveCallback Handler = ImeLeave;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImeLeave(nint handle, nint proxy, nint target)
    {
        var owner = Owner(handle);
        if (target == owner.surface) owner.ExitImeFocus();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImePreeditCallback(nint handle, nint proxy, nint text, int start, int end);
    private static nint ImePreeditAddress => ImePreeditThunk.Address;
    private static class ImePreeditThunk
    {
        private static readonly ImePreeditCallback Handler = ImePreedit;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImePreedit(nint handle, nint proxy, nint text, int start, int end)
    {
        var owner = Owner(handle);
        owner.imePendingPreedit = Marshal.PtrToStringUTF8(text);
        owner.imePendingCursorStart = start;
        owner.imePendingCursorEnd = end;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImeCommitCallback(nint handle, nint proxy, nint text);
    private static nint ImeCommitAddress => ImeCommitThunk.Address;
    private static class ImeCommitThunk
    {
        private static readonly ImeCommitCallback Handler = ImeCommit;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImeCommit(nint handle, nint proxy, nint text) =>
        Owner(handle).imePendingCommit = Marshal.PtrToStringUTF8(text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImeDeleteCallback(nint handle, nint proxy, uint before, uint after);
    private static nint ImeDeleteAddress => ImeDeleteThunk.Address;
    private static class ImeDeleteThunk
    {
        private static readonly ImeDeleteCallback Handler = ImeDelete;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImeDelete(nint handle, nint proxy, uint before, uint after)
    {
        var owner = Owner(handle);
        owner.imeDeleteBefore = before;
        owner.imeDeleteAfter = after;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ImeDoneCallback(nint handle, nint proxy, uint serial);
    private static nint ImeDoneAddress => ImeDoneThunk.Address;
    private static class ImeDoneThunk
    {
        private static readonly ImeDoneCallback Handler = ImeDone;
        internal static readonly nint Address = Marshal.GetFunctionPointerForDelegate(Handler);
    }
    private static void ImeDone(nint handle, nint proxy, uint serial) => Owner(handle).FinishImeBatch(serial);

    private void FinishImeBatch(uint serial)
    {
        string preedit = imePendingPreedit, commit = imePendingCommit;
        int first = imePendingCursorStart, last = imePendingCursorEnd;
        uint before = imeDeleteBefore, after = imeDeleteAfter;
        imePendingPreedit = imePendingCommit = null;
        imePendingCursorStart = imePendingCursorEnd = 0;
        imeDeleteBefore = imeDeleteAfter = 0;
        if (!imeFocused || imeEditorSession is not int session || session != nativeInput.TextSession ||
            unchecked((int)(serial - imeEnabledAt)) < 0) return;

        // A mismatched serial still applies edits from the current editor, but not state updates.
        imeCanSync = serial == imeCommitSerial;
        bool clearPrevious = imeHasPreedit;
        imeHasPreedit = !string.IsNullOrEmpty(preedit);
        if (!clearPrevious && !imeHasPreedit && string.IsNullOrEmpty(commit) && before == 0 && after == 0) return;
        imeSequence++;
        nativeInput.QueueIme(() => ApplyImeBatch(session, clearPrevious, commit, before, after, preedit, first, last));
    }

    private void ApplyImeBatch(int session, bool clearPrevious, string commit, uint before, uint after,
        string preedit, int first, int last)
    {
        var state = nativeInput.EditorState;
        if (session != nativeInput.TextSession || state == null) return;
        if (clearPrevious) nativeInput.ComposeText(string.Empty, 0, 0);
        if (session != nativeInput.TextSession) return;
        if ((before != 0 || after != 0) && !state.IsSecure)
        {
            string value = state.Text;
            int start = MoveUtf8(value, state.SelectionStart, before, true);
            int end = MoveUtf8(value, state.SelectionEnd, after, false);
            // Never split a code point or delete beyond the document for a malformed byte range.
            if ((uint)Encoding.UTF8.GetByteCount(value.AsSpan(start, state.SelectionStart - start)) == before &&
                (uint)Encoding.UTF8.GetByteCount(value.AsSpan(state.SelectionEnd, end - state.SelectionEnd)) == after)
            {
                string replacement = commit ?? value[state.SelectionStart..state.SelectionEnd];
                int caret = start + replacement.Length;
                int anchor = commit == null ? start : caret;
                nativeInput.ApplyTextEdit(TextInputEdit.ReplaceRange(start, end, replacement, anchor, caret));
            }
            else nativeInput.CommitText(commit);
        }
        else nativeInput.CommitText(commit);
        if (session != nativeInput.TextSession) return;
        if (!string.IsNullOrEmpty(preedit))
        {
            int a = MoveUtf8(preedit, 0, (uint)Math.Max(0, first), false);
            int b = MoveUtf8(preedit, 0, (uint)Math.Max(0, last), false);
            nativeInput.ComposeText(preedit, Math.Min(a, b), Math.Abs(b - a));
        }
        if (session == nativeInput.TextSession && (!string.IsNullOrEmpty(commit) || before != 0 || after != 0))
            imeProtocolEditorState = nativeInput.EditorState;
    }
}
