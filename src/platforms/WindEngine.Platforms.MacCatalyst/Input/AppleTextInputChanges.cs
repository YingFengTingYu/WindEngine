using WindEngine.Input;
using WindEngine.Text.Unicode;

namespace WindEngine.Platforms.MacCatalyst.Input;

internal sealed class AppleTextInputChanges
{
    private record struct Replacement(string Source, int Start, int End, string Text);

    private Replacement? proposed;
    private (string Source, int Start, int End)? marked;

    internal bool IsComposing { get; private set; }

    internal void ProposeReplacement(string source, long start, long length, string text)
    {
        proposed = start >= 0 && start <= source.Length && length >= 0 && length <= source.Length - start
            ? new(source, (int)start, (int)(start + length), text)
            : null;
    }

    internal TextCompositionEventArgs ObserveMarkedText(string committed, string snapshot, int start, string text, int anchor, int caret)
    {
        IsComposing = true;
        proposed = null;
        marked = null;
        int end = committed.Length - (snapshot.Length - text.Length - start);
        if (TryReadReplacement(committed, snapshot, start, end, out var replacement) && replacement.SequenceEqual(text))
        {
            marked = (committed, start, end);
            return new TextCompositionEventArgs(text, anchor - start, caret - anchor) { ReplacementRange = (start, end) };
        }
        return new(text, anchor - start, caret - anchor);
    }

    internal void Reset()
    {
        proposed = null;
        marked = null;
        IsComposing = false;
    }

    internal bool RemovedMarkedReplacement(string committed, string snapshot) =>
        marked is { } range && range.Source == committed &&
        TryReadReplacement(committed, snapshot, range.Start, range.End, out var replacement) && replacement.IsEmpty;

    internal TextInputEdit CreateEdit(string previous, string current, int anchor, int caret)
    {
        // UIKit can report a selection change before reporting the mutation.
        if (previous == current)
        {
            if (IsComposing) Reset();
            return TextInputEdit.SetSelection(anchor, caret);
        }

        var proposal = proposed;
        var preedit = marked;
        Reset();
        if (proposal is { Text.Length: > 0 } p && p.Source == previous &&
            TryReadReplacement(previous, current, p.Start, p.End, out var replacement) && replacement.SequenceEqual(p.Text))
            return TextInputEdit.ReplaceRange(p.Start, p.End, p.Text, anchor, caret);

        // A candidate may commit without a delegate proposal, or with a range in the marked snapshot.
        if (preedit is { } m && m.Source == previous &&
            TryReadReplacement(previous, current, m.Start, m.End, out replacement) && !replacement.IsEmpty)
            return TextInputEdit.ReplaceRange(m.Start, m.End, replacement.ToString(), anchor, caret);

        // Compare whole graphemes. A code-unit diff can split a surrogate pair or strip
        // the shared base of a sequence. For deletions this also keeps the editor's
        // whole-grapheme deletion rule from widening a native component deletion.
        int[] oldStarts = UnicodeBreaks.Starts(previous);
        int[] newStarts = UnicodeBreaks.Starts(current);
        int oldIndex = oldStarts.Length, newIndex = newStarts.Length;
        int prefix = 0;
        while (prefix < oldIndex && prefix < newIndex &&
            Element(previous, oldStarts, prefix).SequenceEqual(Element(current, newStarts, prefix)))
            prefix++;

        while (oldIndex > prefix && newIndex > prefix &&
            Element(previous, oldStarts, oldIndex - 1).SequenceEqual(Element(current, newStarts, newIndex - 1)))
        {
            oldIndex--;
            newIndex--;
        }

        int start = Boundary(oldStarts, prefix, previous.Length);
        int oldEnd = Boundary(oldStarts, oldIndex, previous.Length);
        int newEnd = Boundary(newStarts, newIndex, current.Length);
        return TextInputEdit.ReplaceRange(start, oldEnd, current[start..newEnd], anchor, caret);
    }

    private static bool TryReadReplacement(string previous, string current, int start, int end, out ReadOnlySpan<char> replacement)
    {
        replacement = default;
        if (start < 0 || end < start || end > previous.Length) return false;

        int currentEnd = current.Length - (previous.Length - end);
        if (currentEnd < start ||
            TextInputState.NormalizeUtf16Index(previous, start) != start || TextInputState.NormalizeUtf16Index(previous, end) != end ||
            TextInputState.NormalizeUtf16Index(current, start) != start || TextInputState.NormalizeUtf16Index(current, currentEnd) != currentEnd ||
            !previous.AsSpan(0, start).SequenceEqual(current.AsSpan(0, start)) ||
            !previous.AsSpan(end).SequenceEqual(current.AsSpan(currentEnd))) return false;

        replacement = current.AsSpan(start, currentEnd - start);
        return true;
    }

    private static int Boundary(int[] starts, int index, int length) => index == starts.Length ? length : starts[index];

    private static ReadOnlySpan<char> Element(string text, int[] starts, int index) =>
        text.AsSpan(starts[index], Boundary(starts, index + 1, text.Length) - starts[index]);
}
