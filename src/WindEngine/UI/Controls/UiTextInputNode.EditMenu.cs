using WindEngine.Input;
using WindEngine.UI.Geometry;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    internal enum EditCommand { SelectAll, Cut, Copy, Paste }
    private (Task<string> Read, TextSnapshot Selection, IAsyncClipboardReader Clipboard)? pendingPaste;
    private (Task<bool> Write, TextSnapshot Selection, IAsyncClipboardHandler Clipboard)? pendingCut;

    internal bool CanEdit(EditCommand command)
    {
        if (!IsFocused || IsComposing) return false;
        return command switch
        {
            EditCommand.SelectAll => Text.Length != 0,
            EditCommand.Cut when IsReadOnly => false,
            EditCommand.Copy or EditCommand.Cut => PasswordChar == '\0' && HasSelection && Services?.TextClipboard != null,
            EditCommand.Paste => !IsReadOnly && Services?.TextClipboard != null,
            _ => false
        };
    }

    internal bool ExecuteEditCommand(EditCommand command)
    {
        if (!CanEdit(command)) return command == EditCommand.SelectAll;
        var clipboard = Services?.TextClipboard;
        switch (command)
        {
            case EditCommand.SelectAll:
                SetSelection(0, Text.Length);
                break;
            case EditCommand.Copy:
                clipboard.SetClipboardText(GetSelectedText());
                break;
            case EditCommand.Cut:
                CutSelection(clipboard);
                break;
            case EditCommand.Paste when clipboard is IAsyncClipboardReader reader:
                pendingPaste = (ReadClipboard(reader), editor.Snapshot, reader);
                CompletePendingPaste();
                break;
            case EditCommand.Paste:
                string value = clipboard.GetClipboardText();
                if (!string.IsNullOrEmpty(value)) InsertText(value);
                break;
        }
        return true;
    }

    private static async Task<string> ReadClipboard(IAsyncClipboardReader clipboard)
    {
        try { return await clipboard.TryGetClipboardTextAsync().ConfigureAwait(false); }
        catch (Exception) { return null; }
    }

    internal void CompletePendingPaste()
    {
        if (pendingPaste is not { } paste || !paste.Read.IsCompletedSuccessfully) return;
        pendingPaste = null;
        if (!string.IsNullOrEmpty(paste.Read.Result) && !IsReadOnly && IsFocused && !IsComposing &&
            ReferenceEquals(ActiveTextInput, paste.Clipboard) && paste.Selection.Matches(editor))
            InsertText(paste.Read.Result);
    }

    private void CutSelection(IClipboardHandler clipboard)
    {
        string selected = GetSelectedText();
        var original = editor.Snapshot;
        if (clipboard is IAsyncClipboardHandler asyncClipboard)
        {
            pendingCut = (WriteClipboardAsync(asyncClipboard, selected), original, asyncClipboard);
            CompletePendingCut();
        }
        else
        {
            clipboard.SetClipboardText(selected);
            if (CanCut && original.Matches(editor)) ApplyChange(editor.DeleteSelection());
        }
    }

    private static async Task<bool> WriteClipboardAsync(IAsyncClipboardHandler clipboard, string text)
    {
        try
        {
            return await clipboard.TrySetClipboardTextAsync(text).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal void CompletePendingCut()
    {
        if (pendingCut is not { } cut || !cut.Write.IsCompletedSuccessfully) return;
        pendingCut = null;
        if (cut.Write.Result && !IsReadOnly && IsFocused && !IsComposing && ReferenceEquals(ActiveTextInput, cut.Clipboard) &&
            cut.Selection.Matches(editor))
        {
            ApplyChange(editor.DeleteSelection());
        }
    }

    private string GetSelectedText() => Text[editor.Selection.Start..editor.Selection.End];

    internal bool PrepareEditMenu(UiPoint? point, bool touch)
    {
        if (!IsFocused || IsComposing || Font == null) return false;
        if (point is not { } position) return true;
        var hit = GetPointerCaret(ClampDragHit(AbsoluteToLocal(position)), preferContainingCell: touch);
        if (touch && Text.Length != 0)
        {
            var (start, end) = WordAt(hit);
            SetSelection(start, end);
        }
        else if (!HasSelection)
            SetSelection(hit, hit);
        return true;
    }

    internal bool HasEditSelection => HasSelection;

    internal UiRect GetEditCaretBounds(bool first)
    {
        if (Font == null) return GetAbsoluteBounds();
        var bounds = PrepareLayout().EndpointBounds(first ? SelectionAnchor : Caret);
        return bounds == UiRect.Empty ? UiRect.Empty : LocalToAbsolute(bounds);
    }

    internal void DragEditHandle(bool first, UiPoint point)
    {
        if (!IsFocused || IsComposing) return;
        var hit = GetPointerCaret(ClampDragHit(AbsoluteToLocal(point)));
        if (first) SetSelection(hit, Caret);
        else SetSelection(SelectionAnchor, hit);
    }
}
