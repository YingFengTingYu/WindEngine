using WindEngine.Input;
using WindEngine.UI.Controls;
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
    internal bool RevealPassword { get; set; }
    internal SingleLineBreakMode BreakMode { get; set; }
    internal int MaxGraphemes { get; private set; } = int.MaxValue;
    internal Predicate<string> InputFilter { get; set; }
    internal TextRejection? Rejection { get; private set; }
    internal bool CanUndo => !Composition.Active && history.CanUndo;
    internal bool CanRedo => !Composition.Active && history.CanRedo;
    internal void ClearHistory() => history.Clear();
    internal void BreakTyping() => history.BreakTyping();
    private TextInputPolicy Policy => new(Multiline, MaxLength, BreakMode);

    internal TextRejection? TakeRejection()
    {
        var reason = Rejection;
        Rejection = null;
        return reason;
    }

    internal TextEditChange SetMaxGraphemes(int limit)
    {
        MaxGraphemes = limit;
        history.Clear();
        return SetText(Text);
    }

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
        string accepted = Accept(value, 0, Text.Length);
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
        history.BreakTyping();
        if (Selection == next) return TextEditChange.None;
        Selection = next;
        Composition = default;
        return TextEditChange.Selection;
    }

    internal void Compose(TextCompositionEventArgs input)
    {
        history.BreakTyping();
        Composition = TextComposition.Create(Text, Selection, Policy, input);
    }

    internal TextEditChange CancelComposition()
    {
        if (!Composition.Active) return TextEditChange.None;
        Composition = default;
        return TextEditChange.Composition;
    }

    internal TextEditChange Insert(string value, bool typing = false)
    {
        int start = Selection.Start, end = Selection.End;
        string accepted = Accept(value, start, end);
        if (accepted.Length == 0) return TextEditChange.None;
        var change = Replace(start, end, accepted, typing);
        if (change == Replacement.Rejected) return CancelComposition();
        var next = TextSelection.Collapsed(new(navigation.Clamp(start + accepted.Length), TextAffinity.Upstream));
        if (change == Replacement.Unchanged) return next == Selection ? CancelComposition() : Select(next);
        Selection = next;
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
        if (Replace(start, end, string.Empty) != Replacement.Changed) return TextEditChange.None;
        Selection = TextSelection.Collapsed(new(navigation.Clamp(start)));
        return TextEditChange.Text;
    }

    private string Accept(string value, int start, int end)
    {
        value ??= string.Empty;
        string accepted = Policy.Accept(value, Text.Length - (end - start), out var reason);
        Rejection = reason;

        // Count the resulting document, since inserting a mark may extend the previous grapheme.
        if (MaxGraphemes == int.MaxValue || accepted.Length == 0) return accepted;
        string candidate = start == 0 && end == Text.Length ? accepted :
            BclCompat.Concat(Text.AsSpan(0, start), accepted.AsSpan(), Text.AsSpan(end));
        int count = 0, suffix = start + accepted.Length, tail = 0;
        foreach (var (offset, _) in UnicodeBreaks.Elements(candidate))
        {
            count++;
            if (offset >= suffix) tail++;
        }
        if (count <= MaxGraphemes) return accepted;
        Rejection = TextRejection.GraphemeLimit;
        int keep = Math.Max(0, MaxGraphemes - tail);
        int cut = UnicodeBreaks.Elements(candidate).Skip(keep).First().Start;
        return accepted[..Math.Clamp(cut - start, 0, accepted.Length)];
    }

    private enum Replacement { Unchanged, Changed, Rejected }

    private Replacement Replace(int start, int end, string accepted, bool typing = false)
    {
        string next = BclCompat.Concat(Text.AsSpan(0, start), accepted.AsSpan(), Text.AsSpan(end));
        if (next == Text) return Replacement.Unchanged;
        // A deletion can also split a cluster, for example when removing a joiner.
        if (MaxGraphemes != int.MaxValue && UnicodeBreaks.Elements(next).Skip(MaxGraphemes).Any())
        {
            Rejection = TextRejection.GraphemeLimit;
            return Replacement.Rejected;
        }
        if (InputFilter != null && !InputFilter(next))
        {
            Rejection = TextRejection.Filter;
            return Replacement.Rejected;
        }
        if (!Secure)
            history.Record(Snapshot, typing && !Composition.Active && Selection.IsEmpty &&
                start == end && start == Selection.Caret.Offset && accepted.Length > 0 &&
                !char.IsWhiteSpace(accepted, 0) && UnicodeBreaks.GraphemeLength(accepted) == accepted.Length);
        SetDocument(next);
        return Replacement.Changed;
    }

    internal TextEditChange DropSelection(int target, bool copy)
    {
        int start = Selection.Start, end = Selection.End;
        if (Secure || Composition.Active || start == end || target >= start && target <= end) return TextEditChange.None;
        string selected = Text[start..end];
        string rest = copy ? Text : Text.Remove(start, end - start);
        if (copy && selected.Length > MaxLength - Text.Length)
        {
            Rejection = TextRejection.LengthLimit;
            return TextEditChange.None;
        }
        if (!copy && target > end) target -= selected.Length;
        var change = Replace(0, Text.Length, rest.Insert(target, selected));
        if (change != Replacement.Changed) return TextEditChange.None;
        Selection = navigation.Clamp(new(new(target), new(target + selected.Length)));
        return TextEditChange.Text;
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
        history.BreakTyping();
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

        bool typing = edit.SelectionAnchor == edit.SelectionCaret && edit.SelectionCaret == start + accepted.Length;
        var replacement = Replace(start, end, accepted, typing);
        if (replacement == Replacement.Rejected) return CancelComposition();
        bool changed = replacement == Replacement.Changed;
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
        if (!changed) history.BreakTyping();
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
