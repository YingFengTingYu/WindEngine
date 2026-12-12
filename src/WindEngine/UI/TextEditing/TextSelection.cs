using WindEngine.Text;
using WindEngine.Text.HitTesting;

namespace WindEngine.UI.TextEditing;

// Endpoints retain direction and visual affinity even when their UTF-16 offsets coincide.
internal readonly record struct TextSelection(TextCaret Anchor, TextCaret Caret)
{
    internal bool IsEmpty => Anchor.Offset == Caret.Offset;
    internal int Start => Math.Min(Anchor.Offset, Caret.Offset);
    internal int End => Math.Max(Anchor.Offset, Caret.Offset);

    internal static TextSelection Collapsed(TextCaret caret) => new(caret, caret);
    internal TextSelection MoveTo(TextCaret next, bool extend) => new(extend ? Anchor : next, next);
}

internal readonly record struct TextSnapshot(string Text, TextSelection Selection)
{
    internal bool Matches(TextEditorState state) =>
        ReferenceEquals(Text, state.Text) && Selection == state.Selection;
}
