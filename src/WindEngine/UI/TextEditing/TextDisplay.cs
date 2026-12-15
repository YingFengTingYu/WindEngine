using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.Text.Unicode;

namespace WindEngine.UI.TextEditing;

// Transform the preedit preview into the displayed string. A password mask is
// one character per grapheme. Hard line breaks remain real line breaks.
internal sealed class TextDisplay
{
    private string source;
    private char mask;
    private int[] boundaries;
    internal string Text { get; private set; }
    internal TextCaret Caret { get; private set; }

    internal void Update(TextEditorState editor)
    {
        var composition = editor.Composition;
        string preview = composition.Preview ?? editor.Text;
        char nextMask = editor.RevealPassword ? '\0' : editor.PasswordChar;
        if (mask != nextMask || !ReferenceEquals(source, preview))
        {
            mask = nextMask;
            source = preview;
            boundaries = mask == '\0' ? null : [.. UnicodeBreaks.Starts(source), source.Length];
            Text = boundaries == null ? source : string.Create(boundaries.Length - 1, this, static (span, display) =>
            {
                for (int i = 0; i < span.Length; i++)
                {
                    char first = display.source[display.boundaries[i]];
                    span[i] = TextLineBreaker.IsHardBreak(first) ? first : display.mask;
                }
            });
        }
        Caret = ToDisplay(composition.Active ? new(composition.Caret) : editor.Selection.Caret);
    }

    internal int Offset(int offset, bool forward = true)
    {
        if (boundaries == null) return offset;
        int index = Array.BinarySearch(boundaries, Math.Clamp(offset, 0, source.Length));
        return index >= 0 ? index : forward ? ~index : ~index - 1;
    }

    internal TextCaret ToDisplay(TextCaret caret) => caret with { Offset = Offset(caret.Offset) };
    internal TextCaret ToSource(TextCaret caret) => boundaries == null ? caret :
        caret with { Offset = boundaries[caret.Offset] };

    internal bool MaskGraphemesJoin()
    {
        if (mask == '\0') return false;
        // Repeated combining marks can form one display grapheme with no interior stops.
        Span<char> pair = stackalloc char[] { mask, mask };
        return UnicodeBreaks.GraphemeLength(pair) == pair.Length;
    }
}
