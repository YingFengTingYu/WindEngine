using WindEngine.Input;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Unicode;

namespace WindEngine.UI.TextEditing;

// Preedit is a projection of the committed document, never an undoable edit.
// Start and ReplacementEnd belong to the document. Other offsets refer to the preview.
internal readonly record struct TextComposition(string Preview, int Start, int ReplacementEnd, int End,
    int SelectionStart, int SelectionEnd, int Caret)
{
    internal bool Active => Preview != null;
    internal bool HasSelection => SelectionEnd > SelectionStart;

    internal static TextComposition Create(string text, TextSelection selection, TextInputPolicy policy,
        TextCompositionEventArgs input)
    {
        string preedit = policy.Normalize(input.Text);
        if (preedit.Length == 0) return default;
        int start = selection.Start, end = selection.End;
        if (input.ReplacementRange is { } range)
        {
            start = TextInputState.NormalizeUtf16Index(text, Math.Min(range.Start, range.End));
            end = TextInputState.NormalizeUtf16Index(text, Math.Max(range.Start, range.End));
        }
        string preview = BclCompat.Concat(text.AsSpan(0, start), preedit.AsSpan(), text.AsSpan(end));
        int first = start + policy.MapOffset(input.Text, input.SelectionStart, preedit.Length);
        int last = start + policy.MapOffset(input.Text, input.SelectionStart + input.SelectionLength, preedit.Length);
        // The preedit can form a grapheme with text outside its replacement range.
        int caret = 0;
        while (caret < first) caret += UnicodeBreaks.GraphemeLength(preview.AsSpan(caret));
        return new(preview, start, end, start + preedit.Length, first, last, caret);
    }

    internal TextCaret ToCommitted(TextCaret hit)
    {
        if (!Active || hit.Offset <= Start) return hit;
        if (hit.Offset < End) return new(Start);
        return hit with { Offset = ReplacementEnd + (hit.Offset - End) };
    }
}
