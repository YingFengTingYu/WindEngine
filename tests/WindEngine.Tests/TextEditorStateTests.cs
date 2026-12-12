using WindEngine.Input;
using WindEngine;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.UI.Controls;
using WindEngine.UI.TextEditing;

internal static class TextEditorStateTests
{
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    public static void Editing()
    {
        var editor = new TextEditorState();
        editor.SetText("a\u0301👨‍👩‍👧z");
        editor.SetSelection(new(new(editor.Text.Length - 1, TextAffinity.Upstream), new(1)));
        var original = editor.Snapshot;
        Check(editor.Selection.End == editor.Text.Length - 1 && editor.Selection.Start == 0, "Reversed selection split a mark.");
        editor.Insert("X");
        Check(editor.Text == "Xz" && editor.Selection.Caret == new TextCaret(1, TextAffinity.Upstream), "Replacement caret.");
        Check(editor.Undo() && original.Matches(editor), "Undo lost direction or affinity.");
        Check(editor.Redo() && editor.Text == "Xz", "Redo did not restore the replacement.");
        editor.Undo();
        editor.SetSelection(TextSelection.Collapsed(new(2)));
        editor.Delete(1);
        Check(editor.Text == "a\u0301z" && !editor.Redo(), "Delete split a ZWJ sequence or retained a stale redo.");
        editor.Delete(-1);
        Check(editor.Text == "z", "Backspace split a combining sequence.");
        editor.SetText("a\u0301🐈");
        editor.SetMaxLength(3);
        Check(editor.Text == "a\u0301" && !editor.Undo(), "A shorter limit must preserve whole graphemes and clear history.");
        editor.SetSelection(new(new(0), new(2)));
        editor.Insert("🐈");
        editor.SetPasswordChar('*');
        editor.Insert("!");
        Check(editor.Text == "🐈!" && !editor.Undo(), "Secure editing recorded history.");
        editor.SetPasswordChar('\0');
        Check(!editor.Undo() && !editor.Redo(), "History survived a secure mode transition.");

        editor.SetMaxLength(128);
        editor.SetText("");
        for (int i = 0; i < 101; i++) editor.Insert("a");
        for (int i = 0; i < 100; i++) Check(editor.Undo(), "A retained edit was lost.");
        Check(!editor.Undo() && editor.Text == "a", "History must be bounded.");
    }

    public static void NativeInput()
    {
        var editor = new TextEditorState();
        editor.SetText("a\u0301b");
        editor.ApplyNativeEdit(TextInputEdit.ReplaceRange(1, 2, "\u0300", 2, 2));
        Check(editor.Text == "a\u0300b", "Native mark replacement consumed the base character.");
        editor.ApplyNativeEdit(TextInputEdit.ReplaceRange(1, 2, "", 1, 1));
        Check(editor.Text == "b" && editor.Selection.Caret.Offset == 0, "Native deletion left a partial grapheme.");
        editor.SetMultiline(true);
        editor.ApplyNativeEdit(TextInputEdit.ReplaceRange(0, 1, "A\r\nB\rC", 3, 6));
        Check(editor.Text == "A\nB\nC" && editor.Selection == new TextSelection(new(2), new(5)), "CRLF offset remapping.");
        editor.SetSelection(new(new(2, TextAffinity.Upstream), new(5)));
        editor.ApplyNativeEdit(TextInputEdit.SetSelection(2, 3));
        Check(editor.Selection.Anchor.Affinity == TextAffinity.Upstream, "Native selection lost the stationary anchor's affinity.");
        var saved = editor.Snapshot;
        editor.Compose(new("🐈\r\nx", 4, 1) { ReplacementRange = (2, 4) });
        var marked = editor.Composition;
        Check(marked.Preview == "A\n🐈\nxC" && marked.SelectionStart == 5 && marked.SelectionEnd == 6, "Preedit projection.");
        Check(marked.ToCommitted(new(6)).Offset == 4 && marked.ToCommitted(new(3)).Offset == 2, "Preedit hit mapping.");
        Check(saved.Matches(editor) && !editor.Undo(), "Composition touched the document or history.");
        editor.CancelComposition();
        Check(saved.Matches(editor) && editor.Undo() && editor.Text == "b", "Cancellation created an undo step.");
        editor.SetMaxLength(1);
        editor.SetSelection(new(new(0), new(1, TextAffinity.Upstream)));
        var before = editor.Snapshot;
        editor.Compose(new("🐈", 2, 0));
        editor.ApplyNativeEdit(TextInputEdit.ReplaceRange(0, 1, "🐈", 2, 2));
        Check(!editor.Composition.Active && before.Matches(editor) && !editor.Undo(), "Rejected replacement altered the document.");
    }

    public static void Notifications()
    {
        var input = new UiTextInputNode();
        var changes = new List<(string Text, int Anchor, int Caret)>();
        input.TextChanged += (sender, value) =>
        {
            Check(value == sender.Text && !sender.IsComposing, "Observer saw an unfinished edit.");
            changes.Add((value, sender.SelectionStart, sender.CursorIndex));
        };
        input.SetText("ab", notify: false);
        input.SetSelection(2, 1);
        input.ApplyTextComposition(new("字", 1, 0));
        input.ApplyTextComposition(new("字符", 2, 0));
        Check(changes.Count == 0, "Selection or preedit emitted TextChanged.");
        input.CommitTextInput("字");
        Check(input.Undo() && input.Redo(), "IME commit was not a single edit.");
        input.ApplyTextInputEdit(TextInputEdit.SetSelection(0, 1));
        input.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, 1, "新", 1, 1));
        Check(changes.SequenceEqual([("a字", 2, 2), ("ab", 2, 1), ("a字", 2, 2), ("新字", 1, 1)]),
            "Each committed edit must publish its final text and selection exactly once.");
    }
}
