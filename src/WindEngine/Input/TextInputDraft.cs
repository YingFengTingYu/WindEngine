using System.Text;
using WindEngine.Text.Unicode;

namespace WindEngine.Input;

internal static class TextInputDraft
{
    private readonly record struct Change(int Start, int End, string Text)
    {
        public int Delta => Text.Length - (End - Start);
    }

    internal static (string Text, int Anchor, int Caret) Merge(
        string original, string draft, string current, int anchor, int caret, int maxLength)
    {
        var external = FindChanges(original, current);
        var result = new StringBuilder(current.Length);
        int externalIndex = 0, offset = 0, copied = 0, length = current.Length;
        foreach (var edit in FindChanges(original, draft))
        {
            while (externalIndex < external.Count && external[externalIndex].End <= edit.Start &&
                !InsertAtSamePosition(external[externalIndex], edit))
            {
                offset += external[externalIndex++].Delta;
            }

            // An application update wins where the two changes overlap.
            if (externalIndex < external.Count &&
                (external[externalIndex].Start < edit.End || InsertAtSamePosition(external[externalIndex], edit)))
                continue;

            int start = edit.Start + offset, end = edit.End + offset;
            int room = Math.Max(0, maxLength - (length - (end - start)));
            string text = TextInputState.TruncateUtf16(edit.Text, room);
            if (text.Length == 0 && edit.Text.Length != 0) continue;

            result.Append(current.AsSpan(copied, start - copied));
            result.Append(text);
            copied = end;
            length += text.Length - (end - start);
        }
        result.Append(current.AsSpan(copied));
        string merged = result.ToString();

        var changes = FindChanges(draft, merged);
        return (merged, MapIndex(anchor, changes), MapIndex(caret, changes));
    }

    private static bool InsertAtSamePosition(Change a, Change b) =>
        a.Start == a.End && b.Start == b.End && a.Start == b.Start;

    private static int MapIndex(int index, List<Change> changes)
    {
        int offset = 0;
        foreach (var change in changes)
        {
            if (index < change.Start) break;
            if (index <= change.End) return change.Start + offset + Math.Min(index - change.Start, change.Text.Length);
            offset += change.Delta;
        }
        return index + offset;
    }

    private static List<Change> FindChanges(string before, string after)
    {
        List<Change> changes = [];
        if (before == after) return changes;

        int[] oldStarts = UnicodeBreaks.Starts(before);
        int[] newStarts = UnicodeBreaks.Starts(after);
        int first = 0, oldEnd = oldStarts.Length, newEnd = newStarts.Length;
        while (first < oldEnd && first < newEnd && Equal(first, first)) first++;
        while (oldEnd > first && newEnd > first && Equal(oldEnd - 1, newEnd - 1))
        {
            oldEnd--;
            newEnd--;
        }

        int rows = oldEnd - first + 1, columns = newEnd - first + 1;
        // Bound the work for large replacements. A single coarse change is safe
        // in that case: it can conflict with more edits, but preserves application text.
        if (rows == 1 || columns == 1 || (long)rows * columns > 256 * 1024)
        {
            Add(first, oldEnd, first, newEnd);
            return changes;
        }

        var matching = new int[rows * columns];
        for (int row = rows - 2; row >= 0; row--)
        for (int column = columns - 2; column >= 0; column--)
        {
            int cell = row * columns + column;
            matching[cell] = Equal(first + row, first + column)
                ? 1 + matching[cell + columns + 1]
                : Math.Max(matching[cell + columns], matching[cell + 1]);
        }

        int oldIndex = first, newIndex = first, oldStart = first, newStart = first;
        while (oldIndex < oldEnd && newIndex < newEnd)
        {
            if (Equal(oldIndex, newIndex))
            {
                Add(oldStart, oldIndex, newStart, newIndex);
                oldStart = ++oldIndex;
                newStart = ++newIndex;
            }
            else
            {
                int cell = (oldIndex - first) * columns + newIndex - first;
                if (matching[cell + columns] >= matching[cell + 1]) oldIndex++;
                else newIndex++;
            }
        }
        Add(oldStart, oldEnd, newStart, newEnd);
        return changes;

        bool Equal(int a, int b)
        {
            int aStart = Boundary(before, oldStarts, a), aEnd = Boundary(before, oldStarts, a + 1);
            int bStart = Boundary(after, newStarts, b), bEnd = Boundary(after, newStarts, b + 1);
            return before.AsSpan(aStart, aEnd - aStart).SequenceEqual(after.AsSpan(bStart, bEnd - bStart));
        }

        void Add(int aStart, int aEnd, int bStart, int bEnd)
        {
            if (aStart == aEnd && bStart == bEnd) return;
            changes.Add(new(Boundary(before, oldStarts, aStart), Boundary(before, oldStarts, aEnd),
                after[Boundary(after, newStarts, bStart)..Boundary(after, newStarts, bEnd)]));
        }
    }

    private static int Boundary(string text, int[] starts, int index) =>
        index == starts.Length ? text.Length : starts[index];
}
