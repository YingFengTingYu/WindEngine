#nullable enable annotations
using WindEngine.Input;
namespace WindEngine.Platforms.Uwp;

internal sealed class UwpTextComposition
{
    private (int Start, int OriginalEnd, int DraftEnd)? replacement;

    internal bool Active { get; private set; }

    internal void Start()
    {
        replacement = null;
        Active = true;
    }

    // CoreText ranges refer to the current draft. Once we have replaced part
    // of the committed document, the original and draft ends can differ.
    internal void Replace(int start, int end, int length)
    {
        if (replacement is { } prior)
            replacement = (Math.Min(start, prior.Start), prior.OriginalEnd + Math.Max(0, end - prior.DraftEnd),
                Math.Max(end, prior.DraftEnd) + length - (end - start));
        else
            replacement = (start, end, start + length);
    }

    internal TextCompositionEventArgs Preview(string draft, int start, int end)
    {
        if (replacement is not { } range) return new(string.Empty, 0, 0);
        int selectionStart = Math.Clamp(start, range.Start, range.DraftEnd);
        int selectionEnd = Math.Clamp(end, selectionStart, range.DraftEnd);
        return new TextCompositionEventArgs(draft[range.Start..range.DraftEnd], selectionStart - range.Start, selectionEnd - selectionStart)
        {
            ReplacementRange = (range.Start, range.OriginalEnd)
        };
    }

    internal TextInputEdit? Finish(string original, string draft, int start, int end)
    {
        // Cancellation can restore the original document or erase the draft
        // span entirely. A real deletion outside composition is a regular edit.
        TextInputEdit? edit = replacement is { } range && original != draft && range.DraftEnd > range.Start
            ? TextInputEdit.ReplaceRange(range.Start, range.OriginalEnd, draft[range.Start..range.DraftEnd], start, end)
            : null;
        Reset();
        return edit;
    }

    internal void Reset()
    {
        replacement = null;
        Active = false;
    }
}
