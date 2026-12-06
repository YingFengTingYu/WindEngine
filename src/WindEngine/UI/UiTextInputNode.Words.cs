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
}
