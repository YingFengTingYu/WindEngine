using WindEngine.Input;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Unicode;

namespace WindEngine.UI.TextEditing;

internal enum TextEditChange { None, Composition, Selection, Text }

// Committed text and history are independent of the widget, font, clipboard and host.
internal sealed class TextEditorState
{
    private readonly TextEditHistory history = new();
    private readonly TextNavigation navigation = new();
    internal string Text { get; private set; } = string.Empty;
    internal TextSelection Selection { get; private set; }
    internal TextSnapshot Snapshot => new(Text, Selection);
    internal TextComposition Composition { get; private set; }
    internal bool Multiline { get; private set; }
    internal int MaxLength { get; private set; } = int.MaxValue;
    internal char PasswordChar { get; private set; }
    internal bool Secure => PasswordChar != '\0';
    private TextInputPolicy Policy => new(Multiline, MaxLength);

    internal TextEditChange SetMaxLength(int limit)
    {
        limit = Math.Max(0, limit);
        if (limit == MaxLength) return TextEditChange.None;
        MaxLength = limit;
        history.Clear();
        return Text.Length > limit ? SetText(Text) : TextEditChange.None;
    }

    internal TextEditChange SetMultiline(bool value)
    {
        if (Multiline == value) return TextEditChange.None;
        Multiline = value;
        history.Clear();
        Composition = default;
        return SetText(Text);
    }

    internal void SetPasswordChar(char value)
    {
        if (PasswordChar == value) return;
        if (Secure != (value != '\0')) Composition = default;
        PasswordChar = value;
        history.Clear();
    }

    internal TextEditChange SetText(string value)
    {
        string accepted = Policy.Accept(value);
        if (Text == accepted) return TextEditChange.None;
        history.Clear();
        SetDocument(accepted);
        var (anchor, caret) = Selection;
        Selection = navigation.Clamp(new TextSelection(new(anchor.Offset), new(caret.Offset)));
        return TextEditChange.Text;
    }

    internal TextSelection WordAt(TextCaret hit, DictionaryLineBreaks dictionary) =>
        navigation.WordAt(hit, dictionary, Secure);

    internal TextSelection Move(int direction, bool extend, DictionaryLineBreaks words) =>
        navigation.Move(Selection, direction, extend, words, Secure);

    internal TextEditChange SetSelection(TextSelection requested) => Select(navigation.Clamp(requested));

    private TextEditChange Select(TextSelection next)
    {
        if (Selection == next) return TextEditChange.None;
        Selection = next;
        Composition = default;
        return TextEditChange.Selection;
    }

    internal void Compose(TextCompositionEventArgs input) =>
        Composition = TextComposition.Create(Text, Selection, Policy, input);

    internal TextEditChange CancelComposition()
    {
        if (!Composition.Active) return TextEditChange.None;
        Composition = default;
        return TextEditChange.Composition;
    }

    internal TextEditChange Insert(string value)
    {
        int start = Selection.Start, end = Selection.End;
        string accepted = Accept(value, start, end);
        if (accepted.Length == 0) return TextEditChange.None;
        Replace(start, end, accepted);
        Selection = TextSelection.Collapsed(new(navigation.Clamp(start + accepted.Length), TextAffinity.Upstream));
        return TextEditChange.Text;
    }

    internal TextEditChange Delete(int direction, DictionaryLineBreaks wordBreaks = null)
    {
        if (!Selection.IsEmpty) return DeleteSelection();
        int offset = Selection.Caret.Offset;
        int other = wordBreaks == null ? navigation.Step(offset, direction)
            : navigation.WordStart(offset, direction, wordBreaks, Secure);
        return DeleteRange(Math.Min(offset, other), Math.Max(offset, other));
    }

    internal TextEditChange DeleteSelection() => DeleteRange(Selection.Start, Selection.End);

    private TextEditChange DeleteRange(int start, int end)
    {
        if (start == end) return TextEditChange.None;
        Replace(start, end, string.Empty);
        Selection = TextSelection.Collapsed(new(navigation.Clamp(start)));
        return TextEditChange.Text;
    }

    private string Accept(string value, int start, int end) => Policy.Accept(value, Text.Length - (end - start));

    private bool Replace(int start, int end, string accepted, bool skipUnchanged = false)
    {
        string next = BclCompat.Concat(Text.AsSpan(0, start), accepted.AsSpan(), Text.AsSpan(end));
        if (skipUnchanged && next == Text) return false;
        if (!Secure) history.Record(Snapshot);
        SetDocument(next);
        return true;
    }

    private void SetDocument(string text)
    {
        Text = text;
        navigation.Reset(text);
        Composition = default;
    }

    internal bool Undo() => Restore(undo: true);
    internal bool Redo() => Restore(undo: false);

    private bool Restore(bool undo)
    {
        if (Composition.Active || Secure) return false;
        bool restored = undo ? history.Undo(Snapshot, out var saved) : history.Redo(Snapshot, out saved);
        if (!restored) return false;
        SetDocument(saved.Text);
        Selection = saved.Selection;
        return true;
    }

    internal TextEditChange ApplyNativeEdit(TextInputEdit edit)
    {
        if (edit.Kind == TextInputEditKind.SetSelection)
            return Select(NativeSelection(edit.SelectionAnchor, edit.SelectionCaret, changed: false));

        // Native editors send minimal UTF-16 diffs, including changes to a single combining mark.
        // Only plain deletion expands the replacement to whole committed graphemes.
        int requestedStart = TextInputState.NormalizeUtf16Index(Text, Math.Min(edit.ReplacementStart, edit.ReplacementEnd));
        int requestedEnd = TextInputState.NormalizeUtf16Index(Text, Math.Max(edit.ReplacementStart, edit.ReplacementEnd));
        int start = requestedStart, end = requestedEnd;
        if (edit.Text.Length == 0 && start < end)
        {
            start = navigation.Clamp(start, forward: false);
            end = navigation.Clamp(end);
        }
        string accepted = Accept(edit.Text, start, end);
        if (edit.Text.Length > 0 && accepted.Length == 0) return CancelComposition();

        bool changed = Replace(start, end, accepted, skipUnchanged: true);
        int Map(int index)
        {
            if (requestedStart != start || requestedEnd != end)
            {
                int extra = requestedStart - start + end - requestedEnd;
                return index < start ? index : Math.Max(start, index - extra);
            }
            int offset = index - start;
            if (offset > 0 && offset < edit.Text.Length)
                return start + Policy.MapOffset(edit.Text, offset, accepted.Length);
            return TextInputState.RemapReplacementIndex(index, start, edit.Text.Length, accepted.Length);
        }

        var next = NativeSelection(Map(edit.SelectionAnchor), Map(edit.SelectionCaret), changed);
        if (!changed && next == Selection) return CancelComposition();
        Selection = next;
        Composition = default;
        return changed ? TextEditChange.Text : TextEditChange.Selection;
    }

    // Native offsets carry no affinity. Preserve the visual side of unmoved endpoints.
    private TextSelection NativeSelection(int from, int to, bool changed)
    {
        var next = navigation.Clamp(new TextSelection(new(from), new(to)));
        if (changed) return next;
        return new(next.Anchor.Offset == Selection.Anchor.Offset ? Selection.Anchor : next.Anchor,
            next.Caret.Offset == Selection.Caret.Offset ? Selection.Caret : next.Caret);
    }
}
