using WindEngine;
using WindEngine.Input;
using WindEngine.Graphics.Rendering;
using WindEngine.Text;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

internal static partial class UiEditingTests
{
    internal static void EditorOptions()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode
        {
            Font = font, RootServices = app.UI.Services, SelectAllOnFocus = true, Text = "你好", IsReadOnly = true
        };
        field.Arrange(new(0, 0, 180, 42));
        var root = new UiRoot(field);
        var router = root.InputRouter;
        router.SetFocus(field);
        Check(!keyboard.Enabled && field.IsFocused && field.HasSelection && field.SelectedText == "你好" &&
            field.CanCopy && field.Copy() && keyboard.GetClipboardText() == "你好", "Read-only focus and copy.");
        Check(!field.CanCut && !field.CanPaste && !field.Paste() && !field.Cut(), "Read-only edit commands.");
        field.SelectedText = "x";
        field.Clear();
        field.InsertText("x");
        root.KeyDown(KeyCode.Back);
        root.KeyUp(KeyCode.Back);
        field.CommitTextInput("x");
        field.ApplyTextComposition(new("预", 0, 0));
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, 2, "x", 1, 1));
        Check(field.Text == "你好" && !field.IsComposing && !field.CanUndo, "Read-only mutation escaped.");
        field.IsReadOnly = false;
        Check(keyboard.Enabled && keyboard.Starts == 1 && keyboard.State.SelectionEnd == 2, "Resume native input.");
        field.SelectedText = "secret";
        Check(field.CanUndo && field.Undo() && field.CanRedo && field.Redo(), "Public selection replacement.");
        field.PasswordChar = '*';
        field.RevealPassword = true;
        field.SelectAll();
        Check(keyboard.State.IsSecure && !field.CanCopy && !field.CanCut && !field.CanUndo &&
            field.SelectedText == "" && field.GetAccessibilityInfo().Value == null, "Reveal weakened secure mode.");
        field.PasswordChar = '\0';
        field.KeyboardType = TextKeyboardType.Email;
        field.ReturnKeyType = TextReturnKeyType.Next;
        field.AutoCapitalize = false;
        field.AutoCorrect = false;
        field.Suggestions = false;
        Check(keyboard.State.Options == new TextInputOptions(TextKeyboardType.Email, TextReturnKeyType.Next, false, false, false),
            "Options did not update the current keyboard.");
        field.ApplyTextComposition(new("word", 1, 0));
        field.IsReadOnly = true;
        Check(!field.IsComposing && !keyboard.Enabled, "Read-only transition left preedit active.");
        router.SetFocus(null);
    }

    internal static void EditorPolicies()
    {
        var field = new UiTextInputNode { Text = "abc" };
        int changes = 0, selections = 0, carets = 0;
        field.TextChanged += (_, _) => changes++;
        field.SelectionChanged += _ => selections++;
        field.CaretChanged += _ => carets++;
        field.SetSelection(2, 1);
        field.CommitTextInput("b");
        Check(!field.CanUndo && changes == 0 && selections == 2 && carets == 2 &&
            field.CursorIndex == 2 && field.SelectionLength == 0, "Identical input should only collapse selection.");
        field.SetSelection(1, 2);
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(1, 2, "b", 2, 2));
        Check(!field.CanUndo && changes == 0 && selections == 4 && !field.HasSelection, "Identical native input.");
        field.SetText("", false);
        field.CommitTextInput("a");
        field.CommitTextInput("b");
        field.CommitTextInput("c");
        Check(field.Undo() && field.Text == "" && field.Redo() && field.Text == "abc", "Typing undo group.");
        field.InsertText("d");
        Check(field.Undo() && field.Text == "abc", "Explicit insertion merged with typing.");
        field.ClearUndoHistory();
        Check(!field.CanUndo && !field.CanRedo, "History reset.");

        var rejections = new List<TextRejection>();
        field.TextRejected += (_, reason) => rejections.Add(reason);
        field.MaxGraphemes = 1;
        field.SelectAll();
        field.InsertText("👨‍👩‍👧x");
        Check(field.Text == "👨‍👩‍👧" && rejections.Last() == TextRejection.GraphemeLimit, "Family emoji split.");
        field.Text = "a";
        field.SetCursorIndex(1);
        field.InsertText("\u0301");
        Check(field.Text == "a\u0301", "Combining mark extends the committed grapheme.");
        field.MaxGraphemes = 3;
        field.Text = "AZ";
        field.SetCursorIndex(1);
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(1, 1, "🐈狗", 4, 4));
        Check(field.Text == "A🐈Z" && field.CursorIndex == 3, "Grapheme limit lost the untouched suffix.");
        field.SelectAll();
        field.InputFilter = draft => !draft.Contains('!');
        field.ApplyTextComposition(new("!", 1, 0));
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, field.Text.Length, "!", 1, 1));
        Check(rejections.Last() == TextRejection.Filter && field.SelectedText == "A🐈Z" &&
            !field.IsComposing && !field.CanUndo, "Rejected edit changed the document.");
        field.MaxGraphemes = int.MaxValue;
        field.SingleLineBreakMode = SingleLineBreakMode.Space;
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, field.Text.Length, "a\r\nb\nc", 3, 6));
        Check(field.Text == "a b c" && field.SelectionStart == 2 && field.CursorIndex == 5, "Space offset map.");
        field.SingleLineBreakMode = SingleLineBreakMode.Remove;
        field.SelectAll();
        field.InsertText("x\r\ny\u2028z");
        Check(field.Text == "xyz", "Single-line remove.");
        field.MaxLength = 3;
        field.InsertText("q");
        Check(field.Text == "xyz" && rejections.Last() == TextRejection.LengthLimit, "Rejected overlong edit.");
    }

    internal static void ChatEditing()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var field = new UiTextInputNode
        {
            RootServices = app.UI.Services, Font = font, Text = "草稿", Multiline = true,
            SubmitOnEnter = true, AcceptsShiftEnter = true, AcceptsTab = true, MinLines = 1, MaxLines = 3,
            Padding = UiThickness.Zero, Layout = new UiLayoutSpec { Width = 120 }
        };
        var root = new UiRoot(field);
        field.Arrange(new(0, 0, 120, 2 * font.LayoutHeight));
        root.InputRouter.SetFocus(field);
        int submits = 0;
        field.Submitted += (_, _) => submits++;
        void Key(KeyCode key) { root.KeyDown(key); root.KeyUp(key); }
        field.ApplyTextComposition(new("ni", 2, 0));
        Key(KeyCode.Return);
        root.InputRouter.HandleCommand(UiCommand.Activate);
        Check(field.IsComposing && submits == 0 && field.Text == "草稿", "Submitted an unfinished preedit.");
        field.CommitTextInput("你");
        Key(KeyCode.Return);
        field.CommitTextInput("\r");
        Check(submits == 2 && field.Text == "你草稿", "Enter and IME action submit once each.");
        field.Services.KeyDown[(int)KeyCode.Shift] = true;
        Key(KeyCode.Return);
        field.Services.KeyDown[(int)KeyCode.Shift] = false;
        Key(KeyCode.Tab);
        Check(submits == 2 && field.Text == "你\n\t草稿", "Shift+Enter and Tab.");
        field.Validator = draft => draft.Length < 2 ? "Too short" : null;
        field.Clear();
        Key(KeyCode.Return);
        Check(field.HasError && submits == 2, "Invalid drafts may not submit.");
        field.Measure(new(120, 600));
        Check(field.DesiredSize.Height == font.LayoutHeight, "Minimum chat height.");
        field.Text = new string('甲', 40);
        field.Measure(new(120, 600));
        Check(field.DesiredSize.Height == 3 * font.LayoutHeight && !field.HasError, "Soft-wrap height cap.");
        field.TextWrapping = UiTextWrapping.NoWrap;
        field.Measure(new(120, 600));
        Check(field.DesiredSize.Height == font.LayoutHeight, "No-wrap natural height.");
        field.Text = "a\nb\nc\nd";
        field.SetCursorIndex(0);
        Key(KeyCode.Next);
        Check(field.CursorIndex == 4, "Page down did not move by the visible rows.");
        Key(KeyCode.Prior);
        Check(field.CursorIndex == 0, "Page up did not return.");
        root.InputRouter.SetFocus(null);
    }

    internal static void EditorPointerOptions()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var field = new UiTextInputNode
        {
            Font = font, RootServices = app.UI.Services, Text = "abcd", TextAlignment = TextAlignment.Right,
            SelectAllOnFocus = true, ClearButtonEnabled = true, Padding = UiThickness.Zero, DragSelectionEnabled = true
        };
        field.Arrange(new(0, 0, 240, 40));
        var router = new UiInputRouter(field);
        void Pointer(float x, UiPointerPhase phase)
        {
            var p = new UiPoint(x, 20);
            router.HandlePointer(new(UiPointerKind.Mouse, 0, p, p, UiPointerButton.Primary, phase, 0, true));
        }
        int start = field.GetTextInputState().CaretRectangle.X;
        Check(start > 100, "The caret ignored right alignment.");
        Pointer(start, UiPointerPhase.Down);
        Pointer(start, UiPointerPhase.Up);
        Check(field.SelectedText == "abcd", "Initial click collapsed select-on-focus.");
        field.SetCursorIndex(1);
        int inside = field.GetTextInputState().CaretRectangle.X;
        field.SetSelection(0, 2);
        Pointer(inside, UiPointerPhase.Down);
        Pointer(214, UiPointerPhase.Move);
        Pointer(214, UiPointerPhase.Up);
        Check(field.Text == "cdab" && field.SelectedText == "ab" && field.Undo() && field.Text == "abcd",
            "Drag must move the whole selection as one undo step.");
        field.Services.KeyDown[(int)KeyCode.Control] = true;
        Pointer(inside, UiPointerPhase.Down);
        Pointer(214, UiPointerPhase.Move);
        Pointer(214, UiPointerPhase.Up);
        field.Services.KeyDown[(int)KeyCode.Control] = false;
        Check(field.Text == "abcdab" && field.SelectedText == "ab" && field.Undo(), "Ctrl-drag must copy.");
        Pointer(230, UiPointerPhase.Down);
        Pointer(230, UiPointerPhase.Up);
        Check(field.Text == "" && field.Undo() && field.Text == "abcd", "Clear is undoable.");
        router.SetFocus(null);
    }
}
