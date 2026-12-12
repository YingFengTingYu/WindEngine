using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Unicode;

namespace WindEngine.UI.TextEditing;

// One boundary cache per committed text, shared by selection, arrows and deletion.
internal sealed class TextNavigation
{
    private string text = string.Empty;
    private int[] graphemes;
    private int[] words;
    private DictionaryLineBreaks wordDictionary;

    internal void Reset(string value)
    {
        text = value;
        graphemes = null;
        words = null;
        wordDictionary = null;
    }

    private int[] Graphemes => graphemes ??= UnicodeBreaks.Starts(text);

    internal TextSelection Clamp(TextSelection selection)
    {
        var (anchor, caret) = selection;
        return new(anchor with { Offset = Clamp(anchor.Offset, anchor.Offset >= caret.Offset) },
            caret with { Offset = Clamp(caret.Offset, caret.Offset >= anchor.Offset) });
    }

    internal int Clamp(int offset, bool forward = true)
    {
        if (offset <= 0) return 0;
        if (offset >= text.Length) return text.Length;
        int found = Array.BinarySearch(Graphemes, offset);
        if (found >= 0) return offset;
        return At(forward ? ~found : ~found - 1);
    }

    internal int Step(int offset, int direction)
    {
        int i = Array.BinarySearch(Graphemes, offset);
        return At(i >= 0 ? i + direction : direction < 0 ? ~i - 1 : ~i);
    }

    private int At(int index) => index < 0 ? 0 : index < Graphemes.Length ? Graphemes[index] : text.Length;

    private int[] WordOffsets(DictionaryLineBreaks dictionary)
    {
        if (wordDictionary == dictionary && words != null) return words;
        var boundaries = dictionary.WordBoundaries(text);
        wordDictionary = dictionary;
        return words = [.. Graphemes.Where(i => boundaries[i]), text.Length];
    }

    internal TextSelection WordAt(TextCaret hit, DictionaryLineBreaks dictionary, bool secure)
    {
        if (text.Length == 0) return default;
        if (secure) return new(new(0), new(text.Length, TextAffinity.Upstream));
        var boundaries = WordOffsets(dictionary);
        int index = Array.BinarySearch(boundaries, hit.Offset);
        int end = index < 0 ? ~index : hit.Affinity == TextAffinity.Upstream ? index : index + 1;
        end = Math.Clamp(end, 1, boundaries.Length - 1);
        return new(new(boundaries[end - 1]), new(boundaries[end], TextAffinity.Upstream));
    }

    internal int WordStart(int offset, int direction, DictionaryLineBreaks dictionary, bool secure)
    {
        if (text.Length == 0) return 0;
        if (secure) return direction < 0 ? 0 : text.Length;
        var boundaries = WordOffsets(dictionary);
        int index = Array.BinarySearch(boundaries, offset);
        if (index >= 0) index += direction;
        else index = direction < 0 ? ~index - 1 : ~index;
        int last = boundaries.Length - 1;
        while (index > 0 && index < last && char.IsWhiteSpace(text[boundaries[index]])) index += direction;
        return boundaries[Math.Clamp(index, 0, last)];
    }

    internal TextSelection Move(TextSelection selection, int direction, bool extend,
        DictionaryLineBreaks wordBreaks, bool secure)
    {
        if (!extend && !selection.IsEmpty)
        {
            bool anchorFirst = selection.Anchor.Offset < selection.Caret.Offset;
            return TextSelection.Collapsed((direction < 0) == anchorFirst ? selection.Anchor : selection.Caret);
        }

        int current = selection.Caret.Offset;
        int next = wordBreaks == null ? Step(current, direction) : WordStart(current, direction, wordBreaks, secure);
        if (wordBreaks != null && current == next) return selection;
        var affinity = wordBreaks != null && next == text.Length ? TextAffinity.Upstream : TextAffinity.Downstream;
        return selection.MoveTo(new(next, affinity), extend);
    }
}
