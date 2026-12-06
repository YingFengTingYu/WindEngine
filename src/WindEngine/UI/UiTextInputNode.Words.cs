namespace WindEngine.UI;

public partial class UiTextInputNode
{
    private (string Text, DictionaryLineBreaks Breaks, int[] Offsets) wordBoundaries;

    private int[] GetWordBoundaries()
    {
        if (Text.Length == 0) return [0];
        if (PasswordChar != '\0') return [0, Text.Length];
        var dictionary = DictionaryBreaks;
        if (ReferenceEquals(wordBoundaries.Text, Text) && wordBoundaries.Breaks == dictionary)
            return wordBoundaries.Offsets;
        var boundaries = dictionary.WordBoundaries(Text);
        int[] offsets = [.. GetGraphemeStarts().Where(i => boundaries[i]), Text.Length];
        wordBoundaries = (Text, dictionary, offsets);
        return offsets;
    }

    private void SelectWordAt(TextCaret hit)
    {
        if (Text.Length == 0)
        {
            SetCursorIndex(0);
            return;
        }

        var boundaries = GetWordBoundaries();
        int index = Array.BinarySearch(boundaries, hit.Offset);
        int end = index < 0 ? ~index : hit.Affinity == TextAffinity.Upstream ? index : index + 1;
        end = Math.Clamp(end, 1, boundaries.Length - 1);
        SetSelection(new TextCaret(boundaries[end - 1]), new TextCaret(boundaries[end], TextAffinity.Upstream));
    }

    private int FindWordStart(int direction)
    {
        var boundaries = GetWordBoundaries();
        int index = Array.BinarySearch(boundaries, CursorIndex);
        if (index >= 0) index += direction;
        else index = direction < 0 ? ~index - 1 : ~index;
        int last = boundaries.Length - 1;
        while (index > 0 && index < last && char.IsWhiteSpace(Text[boundaries[index]])) index += direction;
        return boundaries[Math.Clamp(index, 0, last)];
    }

    private void MoveWord(int direction)
    {
        bool extend = IsShiftDown();
        TextCaret next;
        if (!extend && HasSelection)
        {
            bool anchorFirst = anchor.Offset < caret.Offset;
            bool useAnchor = direction < 0 ? anchorFirst : !anchorFirst;
            next = useAnchor ? anchor : caret;
        }
        else
        {
            int offset = FindWordStart(direction);
            if (offset == CursorIndex) return;
            next = new(offset, offset == Text.Length ? TextAffinity.Upstream : TextAffinity.Downstream);
        }
        SetSelection(extend ? anchor : next, next);
    }
}
