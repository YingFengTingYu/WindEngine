using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Layout;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

internal static partial class UiEditingTests
{
    internal static void RadioGroup()
    {
        var group = new UiRadioGroupNode();
        var easy = group.AddOption("Easy");
        var normal = group.AddOption("Normal");
        var hard = group.AddOption("Hard");
        group.Measure(new(200, 60));
        group.Arrange(new(0, 0, group.DesiredSize.Width, group.DesiredSize.Height));
        Check(easy.Bounds.Width > 0 && easy.Bounds.Height > 0 && normal.Bounds.Left >= easy.Bounds.Right, "Radio options have a clickable natural size.");
        var router = new UiInputRouter(group);
        normal.Enabled = false;
        router.SetFocus(easy);
        int changes = 0;
        group.SelectionChanged += (_, _) => changes++;
        router.HandleCommand(UiCommand.MoveRight);
        Check(router.FocusedNode == hard && hard.IsChecked && !easy.IsChecked && group.SelectedIndex == 2, "Skip disabled options.");
        router.HandleCommand(UiCommand.Activate);
        Check(hard.IsChecked && changes == 1, "Activating the current option preserves it.");
        easy.SetChecked(true);
        Check(group.SelectedIndex == 0 && changes == 2 && !hard.IsChecked, "Programmatic selection is exclusive.");
        group.RemoveChild(hard);
        hard.SetChecked(true);
        Check(group.SelectedIndex == 0, "A removed option cannot mutate the group.");
    }

    internal static void NavigateTrackingEdges()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        const string text = "甲乙丙";
        foreach (int spacing in new[] { 12, -8 })
        {
            using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Editor tracking", Spacing = spacing }, data, _ => face);
            var map = font.GetTextHitMap(text);
            var left = new TextCaret(1, spacing > 0 ? TextAffinity.Upstream : TextAffinity.Downstream);
            var right = new TextCaret(1, spacing > 0 ? TextAffinity.Downstream : TextAffinity.Upstream);
            var field = new UiTextInputNode { Font = font, Padding = UiThickness.Zero, Text = text };
            var root = new UiRoot(field);
            root.InputRouter.SetFocus(field);
            foreach (bool multiline in new[] { false, true })
            {
                field.Multiline = multiline;
                field.Arrange(new(0, 0, 200, 60));
                var point = new UiPoint(map.CaretX(right), 6);
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Up, 0, false));
                Check(field.Caret == right && field.GetTextInputState().CaretRectangle.X == map.CaretX(right),
                    "The pointer can place the editor caret at the right edge of the tracking adjustment.");
                root.KeyDown(KeyCode.Left);
                Check(field.Caret == left && field.GetTextInputState().CaretRectangle.X == map.CaretX(left),
                    "Left must reach the other visual side of the same source boundary.");
                root.KeyDown(KeyCode.Right);
                Check(field.Caret == right && field.GetTextInputState().CaretRectangle.X == map.CaretX(right),
                    "Right must return to the exact side placed by the pointer.");
            }
            root.InputRouter.SetFocus(null);
        }
    }

    internal static void KeepTrackedCaretInsideViewport()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Editor overhang", Spacing = -8 }, data, _ => face);
        using var image = driver.CreateRenderTarget(96, 60);
        var graphics = image.GetGraphics(app.Render);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Padding = UiThickness.Zero,
            FillColor = Color.Black, FocusColor = Color.Black, TextColor = Color.Transparent, CursorColor = Color.White };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        try
        {
            var cases = new (string Text, int Width, TextCaret Caret, int Pixel)[]
            {
                ("i甲", 96, new(1), 0),
                ("甲i", 22, new(1, TextAffinity.Upstream), 21),
            };
            foreach (bool multiline in new[] { false, true })
            {
                field.Multiline = multiline;
                foreach (var (text, width, caret, edge) in cases)
                {
                    field.Text = text;
                    root.UpdateViewport(width, image.Height);
                    field.SetSelection(caret, caret);
                    float x = font.GetTextHitMap(text).CaretX(caret);
                    Check(x < 0 || x >= width, "Expected the unscrolled caret to be outside the viewport.");
                    var rectangle = keyboard.State.CaretRectangle;
                    Check(rectangle == field.GetTextInputState().CaretRectangle && rectangle.X == edge && rectangle.Width == 1,
                        $"The native caret must be inside the viewport at {edge}, got {rectangle.X} (multiline={multiline}).");
                    int y = rectangle.Y + 4;
                    graphics.Clear(Color.Black);
                    field.DrawTree(graphics);
                    Check(driver.ReadArgb(image)[y * image.Width + edge] == -1, "The caret is drawn at the same edge as the native rectangle.");
                    root.MouseDown(edge, y, 0, 1);
                    root.MouseUp(edge, y, 0, 1);
                    Check(field.Caret == caret, "A click on the scrolled caret must recover its precise source affinity.");
                }
            }
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }
    }

    internal static void CollapseSelectionAtCoincidentCarets()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(22);
        var field = new UiTextInputNode { Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        var cases = new (string Text, TextCaret Left, TextCaret Right)[]
        {
            ("A\u200bB", new(1), new(2)),
            ("א\u200bב", new(2), new(1)),
            ("AאבB", new(1, TextAffinity.Upstream), new(3, TextAffinity.Upstream)),
        };
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Arrange(new(0, 0, 200, 60));
            foreach (var (text, left, right) in cases)
            {
                var map = font.GetTextHitMap(text);
                Check(Math.Abs(map.CaretX(left) - map.CaretX(right)) < .001f, "Expected coincident caret positions.");
                foreach (bool reverse in new[] { false, true })
                foreach (var (key, expected) in new[] { (KeyCode.Left, left), (KeyCode.Right, right) })
                {
                    field.Text = text;
                    field.SetSelection(reverse ? right : left, reverse ? left : right);
                    root.KeyDown(key);
                    Check(field.Caret == expected && field.SelectionStart == expected.Offset,
                        $"{key} should collapse the selection to {expected}, reached {field.Caret}.");
                    field.CommitTextInput("X");
                    Check(field.Text == text.Insert(expected.Offset, "X"), "Insertion uses the collapsed source offset.");
                }
            }
        }
        root.InputRouter.SetFocus(null);
    }

    internal static void UnicodeWordSelection()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(16);
        var field = new UiTextInputNode { Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Arrange(new(0, 0, 400, 60));
            foreach (var (text, start, length, hit) in new[]
            {
                ("One can't wait", 4, 5, 7), ("total 3,456.78!", 6, 8, 11), ("X אב״ג Y", 2, 4, 4),
                ("Go e\u0301clair", 3, 7, 3), ("!👩‍💻🙂?", 1, 5, 1), ("甲乙丙", 1, 1, 1)
            })
            {
                field.Text = text;
                field.SetCursorIndex(0);
                var cell = font.GetTextHitMap(text).Cells.Single(c => c.Start == hit);
                DoubleClick((cell.Left + cell.Right) / 2);
                Check(field.SelectionStart == start && field.Caret == new TextCaret(start + length, TextAffinity.Upstream),
                    $"Double-click selected {field.SelectionStart}..{field.CursorIndex} in {text}, expected {start}..{start + length}.");
            }

            field.PasswordChar = '*';
            field.Text = "first second";
            DoubleClick(font.MeasureTextWidth("*"));
            Check(field.SelectionStart == 0 && field.CursorIndex == field.Text.Length,
                "Word selection in a password field does not reveal the positions of source words.");
            field.PasswordChar = '\0';
        }
        root.InputRouter.SetFocus(null);

        void DoubleClick(float x)
        {
            UiPoint point = new(x, 6);
            root.InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, point, point,
                UiPointerButton.Primary, UiPointerPhase.Down, 0, true) { ClickCount = 2 });
            root.InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, point, point,
                UiPointerButton.Primary, UiPointerPhase.Up, 0, false));
        }
    }

    internal static void DoubleClickOverlappingWords()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var asset = new EngineResources(app.Resources).NotoSansCjk.Load();
        using var data = new FontCache(app.Render);
        var face = data.Sources.LoadResidentFace(asset.Value.Bytes, 2);
        using var font = new TrueTypeFont(22, 0, new FontStyleDefinition { Font = "Overlapping words", Spacing = -8 }, data, _ => face);
        const string row = "甲i";
        var map = font.LayoutText(row).Lines.Single().HitMap;
        var outer = map.Cells[0];
        var inner = map.Cells[1];
        Check(outer.Left < inner.Left && inner.Right < outer.Right, "Expected a narrow cell within a wider cell.");
        float beforeOuterEdge = inner.Right + (outer.Right - inner.Right) / 4;
        float insideInner = inner.Right - (inner.Right - inner.Left) / 4;
        var field = new UiTextInputNode { Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Arrange(new(0, 0, 200, 96));
            field.Text = multiline ? row + "\r\n乙" : row;
            Click(beforeOuterEdge, 1);
            Check(field.Caret == new TextCaret(2, TextAffinity.Upstream), "A click still places the nearest insertion caret.");
            Click(beforeOuterEdge, 2);
            Check(field.SelectionStart == 0 && field.CursorIndex == 1,
                $"A double-click outside the narrow cell should select the visible wide grapheme (multiline={multiline}).");
            Click(insideInner, 2);
            Check(field.SelectionStart == 1 && field.CursorIndex == 2,
                $"A double-click on the inner cell should select its nearest visible word (multiline={multiline}).");
        }
        root.InputRouter.SetFocus(null);

        void Click(float x, int count)
        {
            UiPoint p = new(x, 6);
            root.InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, p, p,
                UiPointerButton.Primary, UiPointerPhase.Down, 0, true) { ClickCount = count });
            root.InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, p, p,
                UiPointerButton.Primary, UiPointerPhase.Up, 0, false));
        }
    }

    internal static void DragFromDoubleClickSelectsWholeWords()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var field = new UiTextInputNode { Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.UpdateViewport(400, 96);
        root.InputRouter.SetFocus(field);

        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            string text = multiline ? "alpha beta\nאבג delta" : "alpha beta אבג delta";
            field.Text = text;
            field.Arrange(new(0, 0, 400, 96));
            var layout = ParagraphComposer.Layout(font, text, 400, multiline, int.MaxValue, TextAlignment.Left, TextTrimming.None,
                font.LayoutHeight, editable: multiline);
            var originalStart = new TextCaret(6);
            var originalEnd = new TextCaret(10, TextAffinity.Upstream);
            var targetEnd = new TextCaret(14, TextAffinity.Upstream);

            Send(Point(7), UiPointerPhase.Down, 2);
            Check(field.SelectionAnchor == originalStart && field.Caret == originalEnd, "A double-click starts with the whole original word.");
            Send(Point(2), UiPointerPhase.Move);
            Check(field.SelectionAnchor == originalEnd && field.Caret == new TextCaret(0),
                $"Dragging back keeps the entire initial word selected and stops at the earlier word's beginning (multiline={multiline}).");
            Send(Point(12), UiPointerPhase.Move);
            Check(field.SelectionAnchor == originalStart && field.Caret == targetEnd,
                $"Dragging forward selects the complete RTL word without losing the first word (multiline={multiline}).");
            Send(Point(7), UiPointerPhase.Move);
            Check(field.SelectionAnchor == originalStart && field.Caret == originalEnd, "Returning to the starting word restores its full selection.");
            Send(Point(12), UiPointerPhase.Up);
            Send(Point(2), UiPointerPhase.Down, 1);
            Send(Point(12), UiPointerPhase.Move);
            var characterSelection = field.Caret;
            Send(Point(12), UiPointerPhase.Up);
            Check(characterSelection.Offset > 11 && characterSelection.Offset < 14, "A new single-click drag selects by grapheme again.");

            UiPoint Point(int offset)
            {
                var line = layout.Lines.Single(row => offset >= row.Start && offset < row.Start + row.Length);
                var cell = line.HitMap.Cells.Single(cell => line.Start + cell.Start == offset);
                return new((cell.Left + cell.Right) / 2, line.Top + 6);
            }
        }
        const string repeated = "alpha beta";
        field.Text = string.Join('\n', Enumerable.Repeat(repeated, 4));
        int height = (int)MathF.Floor(2 * font.LayoutHeight);
        root.UpdateViewport(400, height);
        var letter = font.GetTextHitMap(repeated).Cells.Single(cell => cell.Start == 7);
        float wordX = (letter.Left + letter.Right) / 2;
        var outside = new UiPoint(wordX, height + 4);
        Send(new(wordX, 6), UiPointerPhase.Down, 2);
        Send(outside, UiPointerPhase.Move);
        Check(field.Caret == new TextCaret(21, TextAffinity.Upstream), "The visible row is selected by the whole target word.");
        field.UpdateTime(10);
        Check(field.SelectionAnchor == new TextCaret(6) && field.Caret == new TextCaret(32, TextAffinity.Upstream),
            "Holding outside the viewport reveals the next row and preserves whole-word selection.");
        Send(outside, UiPointerPhase.Up);
        root.InputRouter.SetFocus(null);

        void Send(UiPoint p, UiPointerPhase phase, int count = 1)
        {
            root.InputRouter.HandlePointer(new UiPointerEvent(UiPointerKind.Mouse, 0, p, p,
                phase == UiPointerPhase.Move ? UiPointerButton.None : UiPointerButton.Primary, phase, 0, phase != UiPointerPhase.Up) { ClickCount = count });
        }
    }

    internal static void WordEditingShortcuts()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(16);
        var services = app.UI.Services;
        var field = new UiTextInputNode { RootServices = services, Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        const string first = "can't  ", number = "3,456.78 ", emoji = "👩‍💻 ", last = "end";
        const string text = first + number + emoji + last;
        int emojiStart = first.Length + number.Length;
        services.KeyDown[(int)KeyCode.Control] = true;
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Arrange(new(0, 0, 400, 80));
            field.Text = text;
            field.SetCursorIndex(0);
            foreach (int expected in new[] { first.Length, emojiStart, emojiStart + emoji.Length, text.Length })
            {
                Press(KeyCode.Right);
                Check(field.CursorIndex == expected && field.SelectionStart == expected, "Ctrl+Right visits full word starts.");
            }

            var originalAnchor = field.Caret;
            services.KeyDown[(int)KeyCode.Shift] = true;
            Press(KeyCode.Left);
            Press(KeyCode.Left);
            services.KeyDown[(int)KeyCode.Shift] = false;
            Check(field.SelectionAnchor == originalAnchor && field.CursorIndex == emojiStart,
                "Ctrl+Shift preserves the caret anchor and extends by whole words and emoji.");
            services.UpdateCount++;
            Press(KeyCode.Back);
            Check(field.Text == first + number && field.CursorIndex == emojiStart, "A word deletion acts on the existing selection first.");
            Check(field.Undo() && field.Text == text && field.SelectionAnchor == originalAnchor && field.CursorIndex == emojiStart,
                "Undo restores the entire selection with its original direction and affinity.");

            field.SetCursorIndex(emojiStart);
            Press(KeyCode.Delete);
            Check(field.Text == first + number + last && field.CursorIndex == emojiStart && field.Undo() && field.Text == text,
                "Ctrl+Delete removes a complete joined emoji and following space in a single edit.");

            foreach (bool characterFirst in new[] { false, true })
            {
                services.UpdateCount++;
                field.SetCursorIndex(emojiStart);
                if (characterFirst) root.KeyChar(new('\b'));
                Press(KeyCode.Back);
                if (!characterFirst) root.KeyChar(new('\b'));
                Check(field.Text == first + emoji + last && field.CursorIndex == first.Length && field.Undo() && field.Text == text,
                    "Key and character notifications for Ctrl+Backspace delete together only once.");
            }

            services.UpdateCount++;
            field.SetCursorIndex(emojiStart + emoji.Length);
            root.KeyChar(new('\b'));
            Press(KeyCode.Back);
            Press(KeyCode.Back);
            root.KeyChar(new('\b'));
            Check(field.Text == first + last && field.CursorIndex == first.Length,
                "Two paired Ctrl+Backspace presses in one update each delete their own word.");

            field.Text = "ภาษาไทย";
            field.SetCursorIndex(0);
            Press(KeyCode.Right);
            Check(field.CursorIndex == "ภาษา".Length, "Word navigation uses the same dictionary boundary as double-click.");
        }

        field.Text = "can't next";
        field.Arrange(new(0, 0, font.MeasureTextWidth("can't ") + .1f, 80));
        field.SetCursorIndex(0);
        int firstRowY = field.GetTextInputState().CaretRectangle.Y;
        Press(KeyCode.Right);
        Check(field.Caret == new TextCaret("can't ".Length) && field.GetTextInputState().CaretRectangle.Y > firstRowY,
            "A word start at a soft wrap positions the native caret in the row where the word is drawn.");
        services.KeyDown[(int)KeyCode.Control] = false;
        root.InputRouter.SetFocus(null);

        void Press(KeyCode key)
        {
            root.KeyDown(key);
            root.KeyUp(key);
        }
    }

    internal static void RejectedReplacementPreservesSelection()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, MaxLength = 3 };
        var root = new UiRoot(field);
        root.UpdateViewport(160, 60);
        root.InputRouter.SetFocus(field);
        var anchor = new TextCaret(2, TextAffinity.Upstream);
        var caret = new TextCaret(1);
        int changes = 0;
        field.TextChanged += (_, _) => changes++;
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Text = "A甲B";
            field.SetSelection(anchor, caret);
            int before = changes;
            var original = keyboard.State;
            foreach (string value in multiline ? new[] { "👩‍💻" } : new[] { "👩‍💻", "\u2028next" })
            {
                field.CommitTextInput(value);
                Check(field.Text == original.Text && field.SelectionAnchor == anchor && field.Caret == caret,
                    "A rejected committed insertion keeps the reversed selection.");
                field.ApplyTextComposition(new(value, value.Length, 0));
                var result = field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(1, 2, value, value.Length + 1, value.Length + 1));
                Check(result.Text == original.Text && result.SelectionAnchor == anchor.Offset && result.SelectionCaret == caret.Offset &&
                    result.CaretRectangle == original.CaretRectangle && keyboard.State.CaretRectangle == original.CaretRectangle &&
                    field.SelectionAnchor == anchor && field.Caret == caret && changes == before && !field.Undo() && !field.IsComposing,
                    "A rejected native replacement keeps the selected text, its visual caret and the undo history.");
            }

            var accepted = field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(1, 2, "Z👩‍💻", 7, 7));
            Check(accepted.Text == "AZB" && accepted.SelectionCaret == 2 && field.Undo() &&
                field.Text == original.Text && field.SelectionAnchor == anchor && field.Caret == caret,
                "A fitting prefix replaces the selection and records one undo.");
            var deleted = field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(1, 2, "", 1, 1));
            Check(deleted.Text == "AB" && deleted.SelectionCaret == 1 && field.Undo() && field.Text == original.Text,
                "An explicit empty replacement still deletes the requested selection.");
        }
        root.InputRouter.SetFocus(null);
    }

    internal static void UwpCompositionReplacesOriginalSelection()
    {
        var composition = new WindEngine.Platforms.Uwp.UwpTextComposition();
        const string committed = "A旧词Z";
        composition.Start();
        composition.Replace(1, 3, 3); // "旧词" -> "xin"
        var preview = composition.Preview("AxinZ", 2, 4);
        Check(preview.Text == "xin" && preview.ReplacementRange == (1, 3) &&
            preview.SelectionStart == 1 && preview.SelectionLength == 2, "Show the draft at the original selection.");

        composition.Replace(1, 4, 1); // "xin" -> "新"
        var edit = composition.Finish(committed, "A新Z", 2, 2);
        Check(edit?.ReplacementStart == 1 && edit.ReplacementEnd == 3 && edit.Text == "新" &&
            edit.SelectionCaret == 2 && !composition.Active, "Commit the final candidate over the original range.");

        composition.Start();
        composition.Replace(1, 3, 3);
        composition.Replace(1, 4, 0); // Cancel by removing the draft without restoring the original selection.
        Check(composition.Finish(committed, "AZ", 1, 1) == null && !composition.Active,
            "Discarding the marked text must not delete the original selection.");

        composition.Start();
        composition.Replace(1, 3, 3);
        composition.Replace(1, 5, 2); // The candidate also consumes the adjacent Z.
        edit = composition.Finish(committed, "A新词", 3, 3);
        Check(edit?.ReplacementStart == 1 && edit.ReplacementEnd == 4 && edit.Text == "新词",
            "Extend the committed range when the IME expands the current draft.");
    }

    internal static void MergeNativeEditorDraft()
    {
        var editsOnBothSides = TextInputDraft.Merge("aaa\nBBB\nccc", "aaa\nUSER\nccc", "111\nBBB\n333", 8, 4, 100);
        Check(editsOnBothSides == ("111\nUSER\n333", 8, 4), "Keep both app changes and the reversed draft selection.");

        var crossedEdits = TextInputDraft.Merge("base\nx\nold", "user\nx\nend", "base\napp\nold", 4, 10, 100);
        Check(crossedEdits == ("user\napp\nend", 4, 12), "Keep two separate draft changes around an app update.");

        var conflict = TextInputDraft.Merge("A☃B", "A🙂B", "A🧊B", 3, 3, 100);
        Check(conflict == ("A🧊B", 3, 3), "Keep the app's replacement when both sides replace a grapheme.");

        var limited = TextInputDraft.Merge("AAAA\nC", "AAAA\nC🙂X", "1234\nC", 9, 9, 8);
        Check(limited == ("1234\nC🙂", 8, 8), "Apply the length limit to the draft insertion, keeping the app update and a complete scalar.");
    }

    internal static void NativeEmojiReplacement()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new NativeEditKeyboard();
        app.UI.Services.TextInput = keyboard;
        using var input = new InputDispatcher(new EmptyInput(), app.UI);
        var field = new UiTextInputNode { Font = font };
        var root = new UiRoot(field);
        using var handle = app.UI.AddRoot(root);
        root.UpdateViewport(160, 60);
        root.InputRouter.SetFocus(field);
        int changes = 0;
        field.TextChanged += (_, _) => changes++;

        foreach (var (original, replacement, anchor, caret) in new[]
        {
            ("😀", "😁", 3, 3),
            ("🔔", "🤔", 1, 3),
            ("👍🏻", "👍🏽", 5, 5),
            ("👩‍💻", "👩", 3, 3),
            ("✈️", "✈", 2, 2),
            ("smile", "🙂", 3, 3),
        })
        {
            field.Text = "A" + original + "Z";
            field.SetSelection(0, 0);
            int count = changes;
            var accepted = keyboard.PublishEdit(TextInputEdit.ReplaceRange(1, 1 + original.Length, replacement, anchor, caret));
            string expected = "A" + replacement + "Z";
            Check(accepted.Text == expected && field.Text == expected && accepted.SelectionAnchor == anchor &&
                accepted.SelectionCaret == caret && changes == count + 1, $"Commit {original} → {replacement} with the native selection.");
            keyboard.PublishEdit(TextInputEdit.SetSelection(anchor, caret));
            Check(changes == count + 1 && field.Undo() && field.Text == "A" + original + "Z" && field.CursorIndex == 0 && !field.Undo(),
                "A follow-up selection notification leaves one undo step.");
        }

        field.Text = "A👍🏻Z";
        Check(keyboard.PublishEdit(TextInputEdit.ReplaceRange(3, 5, "🏽", 5, 5)).Text == "A👍🏽Z",
            "Honor an explicit modifier replacement.");
        Check(keyboard.PublishEdit(TextInputEdit.ReplaceRange(1, 5, "👍", 3, 3)).Text == "A👍Z",
            "A whole-grapheme replacement can remove a modifier while preserving its base.");

        field.Text = "A😀Z";
        field.SetSelection(1, 3);
        field.MaxLength = 4;
        keyboard.PublishEdit(TextInputEdit.SetSelection(1, 3));
        var limited = keyboard.PublishEdit(TextInputEdit.ReplaceRange(1, 3, "😀😁", 5, 5));
        Check(limited.Text == "A😀Z" && limited.SelectionCaret == 3 && limited.SelectionAnchor == 3,
            "Remap the native caret after truncating a replacement.");

        field.MaxLength = int.MaxValue;
        field.Text = "A🙂Z";
        field.SetCursorIndex(1);
        int beforeWord = field.GetTextInputState().CaretRectangle.X;
        field.Text = "AsmileZ";
        field.SetCursorIndex(field.Text.Length);
        int beforeComposition = changes;
        keyboard.PublishMarkedText("🙂", 0, 2, (1, 6));
        var preview = field.GetTextInputState();
        Check(field.IsComposing && preview.Text == "AsmileZ" && preview.SelectionCaret == 7 &&
            preview.CaretRectangle.X == beforeWord && changes == beforeComposition,
            $"Marked emoji over an earlier word keeps committed text and selection intact. " +
            $"Composing={field.IsComposing}, text={preview.Text}, caret={preview.SelectionCaret}, " +
            $"preview X={preview.CaretRectangle.X} (expected {beforeWord}), changes={changes - beforeComposition}.");
        keyboard.CancelMarkedText();
        var finished = keyboard.PublishEdit(TextInputEdit.ReplaceRange(1, 6, "🙂", 3, 3));
        Check(!field.IsComposing && finished.Text == "A🙂Z" && finished.SelectionCaret == 3 &&
            changes == beforeComposition + 1 && field.Undo() && field.Text == "AsmileZ" && field.CursorIndex == 7,
            "Unmarking commits once at the marked range and retains the post-edit caret.");

        keyboard.PublishMarkedText("🙂", 2, 0, (1, 6));
        keyboard.CancelMarkedText();
        Check(field.Text == "AsmileZ" && !field.IsComposing && !field.Undo(),
            "Cancelling marked text preserves the document without an undo step.");
        root.InputRouter.SetFocus(null);
    }

    internal static void CharacterMessagesCommitWholeScalars()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var field = new UiTextInputNode { Font = font, Text = "XYZ", MaxLength = 3 };
        var root = new UiRoot(field);
        root.UpdateViewport(160, 42);
        root.InputRouter.SetFocus(field);
        field.SetSelection(1, 2);
        const string emoji = "😀";
        var original = field.GetTextInputState();
        root.KeyChar(new(emoji[0]));
        Check(field.Text == original.Text && field.SelectionStart == 1 && field.CursorIndex == 2 && !field.Undo(),
            "The first character message leaves the text, caret and undo history intact.");
        root.KeyChar(new(emoji[1]));
        Check(field.Text == original.Text && field.SelectionStart == 1 && field.CursorIndex == 2 && !field.Undo(),
            "A complete scalar that does not fit preserves the selected text.");

        field.MaxLength = 4;
        root.KeyChar(new(emoji[0]));
        root.KeyChar(new(emoji[1]));
        Check(field.Text == "X😀Z" && field.Caret == new TextCaret(3, TextAffinity.Upstream) && field.Undo() &&
            field.Text == original.Text && field.SelectionStart == 1 && field.CursorIndex == 2 && !field.Undo(),
            "The complete emoji paints at its proper caret and is restored by one undo.");

        root.KeyChar(new(emoji[0]));
        root.InputRouter.SetFocus(null);
        root.InputRouter.SetFocus(field);
        root.KeyChar(new(emoji[1]));
        Check(field.Text == original.Text && field.GetTextInputState().CaretRectangle == original.CaretRectangle,
            "Partial input cannot travel through a focus change.");
        root.KeyChar(new(emoji[0]));
        root.KeyChar(new('Q'));
        root.KeyChar(new(emoji[1]));
        Check(field.Text == "XQZ", "Ordinary input discards an incomplete pair and orphaned low surrogates stay out of text.");
        root.InputRouter.SetFocus(null);
    }

    private class TestKeyboard : ITextInputHandler, IClipboardHandler
    {
        public TextInputState State { get; private set; }
        public bool Enabled { get; private set; }
        public int Starts { get; private set; }
        public int VirtualKeyboardHeight { get; set; }
        public event EventHandler<TextInputReceivedEventArgs> TextInput;
        public void Commit(string text) => TextInput?.Invoke(this, new(text));
        public event EventHandler<TextCompositionEventArgs> TextComposition;
        public void PublishComposition(TextCompositionEventArgs args) => TextComposition?.Invoke(this, args);
        private string clipboardText;
        public string GetClipboardText() => clipboardText;
        public void SetClipboardText(string value) => clipboardText = value;
        public void StartTextInput(TextInputState state)
        {
            if (Enabled) throw new InvalidOperationException("A previous keyboard session is still active.");
            Starts++;
            Enabled = true;
            State = state;
        }
        public void UpdateTextInputState(TextInputState state) => State = state;
        public void StopTextInput() => Enabled = false;
    }

    internal static void DirectScreenInput()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost(300, 200));
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var ui = app.UI;
        var keyboard = new TestKeyboard();
        ui.Services.TextInput = keyboard;
        using var input = new InputDispatcher(new EmptyInput(), ui);
        var panel = ui.ScreenRoot.RootNode.Add(new UiPanelNode());
        var field = panel.Add(new UiTextInputNode { Font = font });
        ui.ScreenInputRouter.SetFocus(field);
        keyboard.PublishComposition(new("wen", 3, 0));
        var keyboardPad = new InputGamePadState(1, InputGamePadButtons.None, default) { IsKeyboard = true };
        int shortcuts = 0;
        ui.ScreenRoot.RootNode.GamepadCommandRequested = (_, _) => { shortcuts++; return true; };
        ui.HandleGamepadState(keyboardPad, 0);
        ui.HandleGamepadState(keyboardPad with { Buttons = InputGamePadButtons.A }, 1);
        Check(shortcuts == 0 && !ui.IsGamepadInputActive, "A simulated controller consumed IME confirmation.");
        var snapshot = ui.GetInputContext();
        Check(snapshot.IsComposing && snapshot.TextInput == field && snapshot.FocusedNode == field &&
            field.IsComposing && ui.GetAccessibilityFocus().Focus == field,
            "A control attached directly to ScreenRoot must accept preedit without a screen registration.");
        keyboard.PublishComposition(new("", 0, 0));
        keyboard.Commit("文字");
        Check(snapshot.IsComposing && !ui.GetInputContext().IsComposing && field.Text == "文字" && keyboard.State.SelectionCaret == 2, "The screen editor lost the IME commit.");
        using var page = ui.AddScreenNode(new UiPanelNode(), null, null, null, null, null, null, null);
        keyboard.Commit("A");
        Check(field.Text == "文字A", "An unrelated registered sibling took the active editor's input.");
        page.Dispose();
        Check(keyboard.Enabled && ui.GetFocusedTextInput() == field, "Removing a sibling page canceled direct input.");
        ui.ScreenRoot.RootNode.RemoveChild(panel);
        keyboard.Commit("X");
        Check(!keyboard.Enabled && field.Text == "文字A", "A removed direct screen editor continued accepting input.");
    }

    internal static void CrossRootTextInput()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        var ui = app.UI;
        ui.Services.TextInput = keyboard;
        var a = new UiTextInputNode { Font = font, Text = "甲", Layout = UiLayoutSpec.Absolute(0, 0, 120, 32) };
        var b = new UiTextInputNode { Font = font, Text = "ب" };
        var panel = new UiPanelNode();
        panel.Add(a);
        using var first = ui.AddRoot(panel);
        using var next = ui.AddRoot(b);
        first.Root.UpdateViewport(160, 40);
        next.Root.UpdateViewport(160, 40);
        first.InputRouter.SetFocus(a);
        Check(!ui.HitTestFocusedTextInput(5, 5), "A covered editor cannot reopen the keyboard through another root.");
        a.ApplyTextComposition(new("pin", 3, 0));
        var original = keyboard.State;
        Check(keyboard.Enabled && original.IsComposing && ui.GetFocusedTextInput() == a, "Preedit started outside the active root.");
        next.FocusDefault();
        Check(!a.IsComposing && a.Text == "甲" && keyboard.Enabled && keyboard.State.Text == b.Text &&
            ui.GetAccessibilityFocus().Focus == b && original.Geometry.FirstRectangle(0, 0) == null,
            "A second root must own the keyboard and candidate geometry exclusively.");
        a.SetCursorIndex(1);
        Check(keyboard.State.Text == b.Text, "A background selection updated the foreground keyboard.");
        next.Dispose();
        Check(ui.HitTestFocusedTextInput(5, 5) && !ui.HitTestFocusedTextInput(140, 5),
            "Only the exposed editor can reopen the keyboard, even while it retains focus.");
        Check(keyboard.Enabled && keyboard.State.Text == a.Text && keyboard.State.SelectionCaret == 1 &&
            !keyboard.State.IsComposing && ui.GetFocusedTextInput() == a, "The previous root lost its caret on return.");
        panel.RemoveChild(a);
        Check(!keyboard.Enabled && ui.GetFocusedTextInput() == null && first.InputRouter.FocusedNode == null,
            "A detached editor continued accepting native edits.");
        using var reused = ui.AddRoot(a);
        reused.FocusDefault();
        first.Dispose();
        Check(keyboard.Enabled && ui.GetFocusedTextInput() == a, "Retiring a previous root stopped the reused editor.");
        reused.InputRouter.SetFocus(null);
        ui.Services.TextInputCaptureRequested = () => reused.InputRouter.SetFocus(null);
        reused.InputRouter.SetFocus(a);
        Check(!keyboard.Enabled && !a.IsFocused && ui.GetFocusedTextInput() == null,
            "Reentrant focus cancellation reopened a stale input session.");
    }

    internal static void BackgroundTapAfterKeyboardDismissal()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost(300, 200));
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var ui = app.UI;
        var keyboard = new ReopenKeyboard();
        ui.Services.TextInput = keyboard;
        var panel = new UiPanelNode { HitTestMode = UiHitTestMode.SelfAndChildren };
        var field = panel.Add(new UiTextInputNode { Font = font, Text = "draft", Layout = UiLayoutSpec.Absolute(0, 0, 120, 32) });
        using var page = ui.AddRoot(panel);
        page.Root.UpdateViewport(300, 200);
        page.InputRouter.SetFocus(field);

        void Tap(int x)
        {
            var touch = new Touch { IdEnt = 1, Location = new FPoint(x, 10) };
            Check(ui.HandleTouchBegan(touch) && ui.HandleTouchEnded(touch), "The page must receive the whole tap.");
        }

        foreach (bool onRelease in new[] { false, true })
        {
            keyboard.RequestOnTouchRelease = onRelease;
            keyboard.RequestAt = null;
            int starts = keyboard.Starts;
            Tap(180);
            Check(ui.GetFocusedTextInput() == field && keyboard.Enabled && keyboard.Starts == starts && keyboard.RequestAt == null,
                "A background tap must not reopen the keyboard when the dismissed IME leaves its session running.");
            Tap(10);
            Check(keyboard.RequestAt?.Kind == UiPointerKind.Touch, "Tapping the editor must still request the keyboard.");

            keyboard.RequestAt = null;
            keyboard.StopTextInput();
            Tap(180);
            Check(!keyboard.Enabled && keyboard.Starts == starts && keyboard.RequestAt == null,
                "A background tap must not restart a session ended by the platform.");
            Tap(10);
            Check(keyboard.Enabled && keyboard.Starts == starts + 1, "Only the editor tap can restart the session.");
        }

        using var other = ui.AddRoot(new UiButtonNode());
        other.Root.UpdateViewport(50, 40);
        Tap(10);
        Check(ui.FocusedRoot == other.Root && !keyboard.Enabled, "Tapping the other root must end the previous session.");
        int beforeReturn = keyboard.Starts;
        Tap(180);
        Check(!keyboard.Enabled && keyboard.Starts == beforeReturn,
            "Returning to a root through its background must not start its remembered editor.");
        Tap(100);
        Check(keyboard.Enabled && keyboard.Starts == beforeReturn + 1,
            "The remembered editor should start normally when tapped.");

        Tap(10);
        Tap(100);
        Check(keyboard.Enabled && keyboard.Starts == beforeReturn + 2,
            "A direct tap on the editor in an inactive root must restart the session exactly once.");
        Tap(10);
        Check(ui.HandleMouseDown(180, 10, 1) && ui.HandleMouseUp(180, 10, 1) &&
            !keyboard.Enabled && keyboard.Starts == beforeReturn + 2, "Mouse activation must also respect the hit target.");
    }

    internal static void FocusedEditorRequestsSoftwareKeyboard()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new ReopenKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = "draft", Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.UpdateViewport(160, 40);
        root.InputRouter.SetFocus(field);
        Check(keyboard.RequestAt == null, "Programmatic focus does not issue a pointer keyboard request.");
        root.InputRouter.SetFocus(null);

        var point = new UiPoint(1, 5);
        var down = new UiPointerEvent(UiPointerKind.Touch, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Down, 0, true);
        root.InputRouter.HandlePointer(down);
        root.InputRouter.HandlePointer(down with { Phase = UiPointerPhase.Up });
        Check(field.IsFocused && keyboard.Enabled && keyboard.RequestAt == (UiPointerKind.Touch, 0),
            "The first touch focuses the editor and passes the touch source to the keyboard handler.");

        keyboard.RequestAt = null;
        field.SetCursorIndex(3);
        root.InputRouter.HandlePointer(down);
        root.InputRouter.HandlePointer(down with { Phase = UiPointerPhase.Up });
        Check(keyboard.RequestAt == (UiPointerKind.Touch, 0) && field.Text == "draft",
            "Another touch requests the keyboard after updating the existing session's caret.");

        var mouseDown = down with { Kind = UiPointerKind.Mouse };
        root.InputRouter.HandlePointer(mouseDown);
        root.InputRouter.HandlePointer(mouseDown with { Phase = UiPointerPhase.Up });
        Check(keyboard.RequestAt == (UiPointerKind.Mouse, 0), "A mouse click retains its own pointer source.");

        keyboard.StopTextInput();
        keyboard.RequestAt = null;
        root.InputRouter.HandlePointer(down);
        root.InputRouter.HandlePointer(down with { Phase = UiPointerPhase.Up });
        Check(keyboard.Enabled && keyboard.RequestAt == null,
            "A touch in the focused editor starts a new session if the platform ended the previous one.");

        keyboard.RequestOnTouchRelease = true;
        root.InputRouter.SetFocus(null);
        var up = down with { Phase = UiPointerPhase.Up };
        root.InputRouter.HandlePointer(down);
        Check(field.IsFocused && keyboard.RequestAt == null, "A release-triggered platform waits for the initial tap to finish.");
        root.InputRouter.HandlePointer(up);
        Check(keyboard.RequestAt == (UiPointerKind.Touch, 0), "The first completed tap requests the keyboard.");

        keyboard.RequestAt = null;
        root.InputRouter.HandlePointer(down);
        root.InputRouter.HandlePointer(down with { Phase = UiPointerPhase.Cancel });
        root.InputRouter.HandlePointer(down);
        root.InputRouter.HandlePointer(up with { Position = new UiPoint(1, 60) });
        root.InputRouter.HandlePointer(mouseDown);
        root.InputRouter.HandlePointer(mouseDown with { Phase = UiPointerPhase.Up });
        Check(keyboard.RequestAt == null, "Cancelled presses, releases outside the editor, and mouse clicks do not request the keyboard.");

        root.InputRouter.HandlePointer(down);
        Check(keyboard.RequestAt == null, "The platform also waits for release on subsequent taps.");
        root.InputRouter.HandlePointer(up);
        Check(keyboard.RequestAt == (UiPointerKind.Touch, 0), "Another completed tap can reopen the keyboard.");
    }

    private sealed class ReopenKeyboard : TestKeyboard, ISoftwareKeyboardHandler
    {
        internal (UiPointerKind Kind, int Caret)? RequestAt { get; set; }
        public bool RequestOnTouchRelease { get; set; }

        public void RequestSoftwareKeyboard(bool fromTouch) => RequestAt = (fromTouch ? UiPointerKind.Touch : UiPointerKind.Mouse, State.SelectionCaret);
    }

    private sealed class NativeEditKeyboard : TestKeyboard, ITextInputEditHandler
    {
        public event EventHandler<TextInputEditEventArgs> TextEdit;

        public void PublishMarkedText(string text, int start, int length, (int, int) replacementRange) =>
            PublishComposition(new(text, start, length) { ReplacementRange = replacementRange });

        public void CancelMarkedText() => PublishComposition(new(string.Empty, 0, 0));

        public TextInputState PublishEdit(TextInputEdit edit)
        {
            var args = new TextInputEditEventArgs(edit);
            TextEdit?.Invoke(this, args);
            return args.AcceptedState;
        }
    }

    private sealed class DeferredClipboard : TestKeyboard, IAsyncClipboardHandler
    {
        internal string RequestedText { get; private set; }
        internal TaskCompletionSource<bool> Write { get; private set; }

        public Task<bool> TrySetClipboardTextAsync(string text)
        {
            RequestedText = text;
            Write = new();
            return Write.Task;
        }
    }

    internal static void NumericInput()
    {
        var number = new UiNumericInputNode { Step = .25m, NumberFormat = new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = "," } };
        number.SetRange(-2, 2);
        number.Arrange(new(0, 0, 150, 32));
        var root = new UiRoot(number);
        root.InputRouter.SetFocus(number.Editor);
        int changes = 0;
        number.ValueChanged += (_, _) => changes++;
        number.Editor.Text = "1,25";
        Check(number.Value == 0 && number.Commit() && number.Value == 1.25m && changes == 1, "Typed drafts use the configured decimal separator.");
        root.KeyDown(KeyCode.Up);
        Check(number.Value == 1.5m && number.Editor.Text == "1,50", "Keyboard steps with exact decimal arithmetic.");
        number.Editor.Text = "-";
        root.KeyDown(KeyCode.Return);
        Check(number.Value == 1.5m && number.Editor.Text == "1,50" && changes == 2, "Invalid draft reverts without a change event.");
        number.Editor.Text = "9999";
        root.InputRouter.SetFocus(number.IncreaseButton);
        Check(number.Value == 2 && changes == 3, "Focus loss clamps to the maximum.");
        root.InputRouter.HandleCommand(UiCommand.Activate);
        Check(number.Value == 2 && changes == 3, "Stepping against a bound is idempotent.");
        number.SetRange(decimal.MinValue, decimal.MaxValue);
        number.Value = decimal.MinValue;
        number.Step = decimal.MaxValue;
        number.StepBy(-1);
        Check(number.Value == decimal.MinValue, "Overflow saturates at the requested bound.");
    }

    internal static void SearchCombo()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        var native = new TestKeyboard();
        app.UI.Services.TextInput = native;
        var page = new UiPanelNode { RootServices = app.UI.Services };
        var combo = page.Add(new UiSearchComboBoxNode { Layout = UiLayoutSpec.Absolute(0, 0, 150, 24), MaxVisibleItems = 3 });
        var layer = page.Add(new UiPopupLayerNode());
        var items = Enumerable.Range(0, 10000).Select(i => i is 200 or 9000 ? "苹果" : $"Item {i}").ToArray();
        combo.SetItems(items, 9000);
        var root = new UiRoot(page);
        page.Measure(new(320, 240)); page.Arrange(new(0, 0, 320, 240));
        var router = root.InputRouter;
        Check(combo.Open(router), "Open search popup.");
        var editor = (UiTextInputNode)router.FocusedNode;
        var list = layer.TopModal.Children.OfType<UiVirtualListNode>().Single();
        Check(native.State.CaretRectangle == editor.GetTextInputState().CaretRectangle, "Popup placement updates the native IME caret.");
        Check(list.Count == 10000 && list.Children.Count < 10 && list.SelectedIndex == 9000, "Bounded row pool on initial open.");
        int changes = 0;
        combo.SelectionChanged += (_, _) => changes++;
        editor.ApplyTextComposition(new("ping", 4, 0));
        root.KeyDown(KeyCode.Return);
        Check(combo.IsOpen && list.Count == 10000 && changes == 0, "Composition confirmation cannot accept a result.");
        editor.CommitTextInput("苹果");
        Check(list.Count == 2 && list.SelectedIndex == 1, "Duplicate labels retain their source indices.");
        root.KeyDown(KeyCode.Up);
        root.KeyDown(KeyCode.Return);
        Check(combo.SelectedIndex == 200 && changes == 1 && router.FocusedNode == combo, "Accept once and restore focus.");
        combo.Open(router);
        editor = (UiTextInputNode)router.FocusedNode;
        editor.Text = "missing";
        editor.SetSelection(0, 7);
        editor.ApplyTextComposition(new("ap", 2, 0));
        Check(editor.Text == "missing" && layer.TopModal.Children.OfType<UiVirtualListNode>().Single().Count == 0, "Preedit preserves a selected query and its result set.");
        editor.ApplyTextComposition(new("", 0, 0));
        root.KeyDown(KeyCode.Return);
        Check(combo.IsOpen && changes == 1, "No results leaves the current value intact.");
        root.KeyDown(KeyCode.Escape);
        Check(!combo.IsOpen && combo.SelectedIndex == 200, "Cancel discards the search draft.");
        combo.Open(router);
        editor = (UiTextInputNode)router.FocusedNode;
        editor.Text = "Item 15";
        editor.CommitTextInput("\r");
        Check(!combo.IsOpen && combo.SelectedIndex == 15, "Native keyboard Done accepts the highlighted result.");
        Check(!native.Enabled, "Detaching the filtered popup releases the native keyboard.");
        var notes = page.Add(new UiTextInputNode { Multiline = true });
        router.SetFocus(notes);
        Check(native.Enabled && native.State.Multiline, "The next field starts a fresh multiline session.");
        page.RemoveChild(notes);
        page.Add(notes);
        router.SetFocus(notes);
        Check(notes.IsFocused && native.Enabled, "Reattaching the same editor reacquires its keyboard session.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Multiline()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(16);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var single = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Padding = new(4), Text = new string('甲', 12) };
        single.Arrange(new(0, 0, 80, 40));
        var singleRoot = new UiRoot(single);
        singleRoot.InputRouter.SetFocus(single);
        single.Text = "甲";
        single.SetCursorIndex(1);
        int committedX = keyboard.State.CaretRectangle.X;
        single.ApplyTextComposition(new("乙丙", 2, 0));
        Check(keyboard.State.CaretRectangle == single.GetTextInputState().CaretRectangle && keyboard.State.CaretRectangle.X > committedX &&
            keyboard.State.Text == "甲", "The native caret follows composition without committing marked text.");
        single.ApplyTextComposition(new("", 0, 0));
        Check(keyboard.State.CaretRectangle.X == committedX, "Cancelling preedit restores the native caret immediately.");
        single.Padding = new(6);
        single.MaxLength = 75;
        Check(keyboard.State.CaretRectangle.X == committedX + 2 && keyboard.State.MaxLength == 75,
            "Presentation and constraint changes update the focused native session at fixed bounds.");
        single.Padding = new(4);
        single.Text = "1\u200FA";
        single.SetCursorIndex(0);
        var rtlLine = font.LayoutText(single.Text).Lines.Single();
        Check(single.GetTextInputState().CaretRectangle.X == 4 + (int)rtlLine.HitMap.CaretX(0),
            "Single-line editing retains the paragraph's resolved direction at a hidden mark.");
        UiPoint leftEdge = new(4, 12);
        single.OnPointerEvent(singleRoot.InputRouter, new(UiPointerKind.Mouse, 0, leftEdge, leftEdge, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
        Check(single.Caret == rtlLine.HitMap.HitTestCaret(0), "Single-line hits use the displayed paragraph map.");
        single.Text = "A👩‍💻B";
        single.SetSelection(6, 1);
        single.CommitTextInput("字");
        single.Services.KeyDown[(int)KeyCode.Control] = true;
        singleRoot.KeyDown((KeyCode)'Z');
        Check(single.Text == "A👩‍💻B" && single.SelectionStart == 6 && single.CursorIndex == 1,
            "Undo restores the full grapheme and the original reversed selection in a single-line field.");
        singleRoot.KeyDown((KeyCode)'Y');
        single.Services.KeyDown[(int)KeyCode.Control] = false;
        Check(single.Text == "A字B" && single.CursorIndex == 2 && keyboard.State.Text == single.Text,
            "Redo restores the committed text, caret, and native input state.");
        single.PasswordChar = '*';
        single.CommitTextInput("x");
        Check(!single.Undo(), "A masked field must keep no edit history.");
        single.PasswordChar = '\0';
        single.Text = new string('甲', 12);
        single.SetCursorIndex(single.Text.Length);
        Check(keyboard.State.CaretRectangle.X == 75, "Before painting, the native caret fits inside the padded right edge.");
        single.Arrange(new(0, 0, 60, 40));
        Check(single.GetTextInputState().CaretRectangle.X == 55, "Resizing updates the single-line caret viewport before painting.");
        single.SetCursorIndex(0);
        Check(keyboard.State.CaretRectangle.X == 4, "Moving back to the beginning immediately scrolls the native caret into view.");
        foreach (bool multiline in new[] { false, true })
        {
            single.Multiline = multiline;
            single.ScaleX = single.ScaleY = 1;
            var unscaled = single.GetTextInputState().CaretRectangle;
            single.ScaleX = 2;
            single.ScaleY = 3;
            var scaled = single.GetTextInputState().CaretRectangle;
            Check(scaled.Width == 2 * unscaled.Width && scaled.Height == 3 * unscaled.Height,
                $"The native caret follows both axes of the editor transform (multiline={multiline}).");
            single.ScaleX = .5f;
            Check(single.GetTextInputState().CaretRectangle.Width == 1,
                $"A subpixel caret still covers a native pixel (multiline={multiline}).");
        }
        singleRoot.InputRouter.SetFocus(null);
        var field = new UiTextInputNode { Multiline = true, Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        CheckMarkedRangePainting(driver, app, field, font);
        field.Arrange(new(0, 0, 160, 48));
        foreach (var (text, width, index) in new[] { ("A            B", 40, 9), ("甲", 5, 1) })
        {
            field.Text = text;
            field.Arrange(new(0, 0, width, 180));
            field.SetCursorIndex(index);
            var rect = field.GetTextInputState().CaretRectangle;
            UiPoint atCaret = new(rect.X, rect.Y + 1);
            field.OnPointerEvent(root.InputRouter, new(UiPointerKind.Mouse, 0, atCaret, atCaret, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
            Check(field.CursorIndex == index && rect.X < width, "Hitting the displayed caret in a narrow row preserves its source offset.");
        }
        field.Arrange(new(0, 0, 160, 48));
        foreach (var (paragraphs, forward, back) in new[] {
            ("A\nא", KeyCode.Right, KeyCode.Left), ("א\nA", KeyCode.Left, KeyCode.Right) })
        {
            field.Text = paragraphs;
            field.SetCursorIndex(0);
            foreach (int expected in new[] { 1, 3, 2, 2 })
            {
                root.KeyDown(forward);
                Check(field.CursorIndex == expected, "Opposite paragraph directions must not cycle across rows.");
            }
            foreach (int expected in new[] { 3, 1, 0, 0 })
            {
                root.KeyDown(back);
                Check(field.CursorIndex == expected, "Reversing direction retraces the same visual stops.");
            }
        }
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Text = "A\u200b\u2060B";
            field.SetCursorIndex(1);
            int invisibleX = field.GetTextInputState().CaretRectangle.X;
            root.KeyDown(KeyCode.Right);
            Check(field.CursorIndex == 2 && field.GetTextInputState().CaretRectangle.X == invisibleX,
                "Western text keeps the insertion stop after a zero-width space.");
            root.KeyDown(KeyCode.Right);
            Check(field.CursorIndex == 3 && field.GetTextInputState().CaretRectangle.X == invisibleX,
                "Moving across a word joiner stays at the same visual position.");
            root.KeyDown(KeyCode.Back);
            Check(field.Text == "A\u200bB" && field.CursorIndex == 2,
                "Backspace at an invisible caret removes just the preceding source grapheme.");
            foreach (var (text, advance, retreat) in new[] {
                ("A\u2067אב\u2069", KeyCode.Right, KeyCode.Left), ("A\u2067אב\u2069C", KeyCode.Right, KeyCode.Left),
                ("א\u2066ab\u2069", KeyCode.Left, KeyCode.Right) })
            {
                field.Text = text;
                field.SetCursorIndex(0);
                var trail = new List<(int Offset, int X)> { (0, field.GetTextInputState().CaretRectangle.X) };
                for (int i = 0; i < 2 * text.Length && field.CursorIndex != text.Length; i++)
                {
                    root.KeyDown(advance);
                    int x = field.GetTextInputState().CaretRectangle.X;
                    Check(advance == KeyCode.Right ? x >= trail[^1].X : x <= trail[^1].X, "An isolate must follow its visual edges.");
                    trail.Add((field.CursorIndex, x));
                }
                Check(field.CursorIndex == text.Length && trail.Select(p => p.Offset).Distinct().Count() == text.Length + 1,
                    "Every insertion boundary inside and outside a reversed isolate must be reachable.");
                for (int i = trail.Count - 2; i >= 0; i--)
                {
                    root.KeyDown(retreat);
                    Check((field.CursorIndex, field.GetTextInputState().CaretRectangle.X) == trail[i], "Reversing across an isolate must retrace its stops.");
                }
            }
            foreach (string isolated in new[] { "A\u200e", "A\u2066B\u2069", "\u200e\u200e" })
            {
                field.Text = isolated;
                field.SetCursorIndex(0);
                for (int i = 0; i < isolated.Length; i++) root.KeyDown(KeyCode.Right);
                Check(field.CursorIndex == isolated.Length, "Arrow keys can leave a directional isolate before insertion.");
                root.KeyDown(KeyCode.Left);
                Check(field.CursorIndex == isolated.Length - 1, "The previous zero-width control is reachable in reverse.");
                root.KeyDown(KeyCode.Right);
                field.CommitTextInput("X");
                Check(field.Text == isolated + "X", "Typing at the end stays outside the isolate.");
            }
            foreach (string controls in new[] { "\u200e\u200e", "\u200eA\u200e" })
            {
                field.Text = controls;
                field.SetCursorIndex(0);
                UiPoint beyondText = new(100, 6);
                field.OnPointerEvent(root.InputRouter, new(UiPointerKind.Mouse, 0, beyondText, beyondText, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
                Check(field.CursorIndex == controls.Length, "Clicking after visible text includes its trailing zero-width controls.");
                field.CommitTextInput("X");
                Check(field.Text == controls + "X", "Pointer placement and insertion use the final source offset.");
            }
            foreach (var (first, second) in new[] { ("ภาษา", "ไทย"), ("မြန်မာနိုင်ငံ", "ဘာသာ"), ("abc", "ไทย") })
            {
                field.Text = first + second + "!";
                var wordMap = font.GetTextHitMap(field.Text);
                void DoubleClick(float x, int from, int to)
                {
                    UiPoint point = new(x, 6);
                    field.OnPointerEvent(root.InputRouter, new UiPointerEvent(UiPointerKind.Mouse, 0, point, point,
                        UiPointerButton.Primary, UiPointerPhase.Down, 0, true) { ClickCount = 2 });
                    Check(field.SelectionStart == from && field.CursorIndex == to,
                        $"Double-click in {field.Text} selected {field.SelectionStart}..{field.CursorIndex}, expected {from}..{to}.");
                }
                var last = wordMap.Cells.Single(c => c.End == first.Length);
                DoubleClick(last.Right - .1f, 0, first.Length);
                DoubleClick(wordMap.Cells.Single(c => c.Start == first.Length).Left + .1f, first.Length, first.Length + second.Length);
            }
            foreach (var (cluster, inside) in new[] { ("e\u0301", 1), ("👩‍💻", 2) })
            {
                field.Text = cluster + "X";
                field.SetCursorIndex(inside);
                Check(field.CursorIndex == cluster.Length, "An interior caret snaps past the complete grapheme.");
                root.KeyDown(KeyCode.Back);
                Check(field.Text == "X" && field.CursorIndex == 0, "Backspace cannot leave a mark or joiner behind.");
                field.Text = cluster + "X";
                field.SetSelection(inside, 0);
                Check(field.SelectionStart == cluster.Length && field.CursorIndex == 0, "Reverse selections include the full grapheme.");
                field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, inside, "", 0, 0));
                Check(field.Text == "X", "Native deletion covers the complete grapheme.");
            }
            field.Text = "👍🏻";
            field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(2, 4, "🏽", 4, 4));
            Check(field.Text == "👍🏽" && field.CursorIndex == 4, "Minimal IME replacement diffs retain the base emoji.");
            field.MaxLength = 2;
            Check(field.Text.Length == 0, "A UTF-16 length limit cannot leave a partial emoji.");
            field.MaxLength = int.MaxValue;
            field.Text = "AאבB";
            var map = font.GetTextHitMap(field.Text);
            var upstream = new TextCaret(1, TextAffinity.Upstream);
            var after = new TextCaret(1);
            float left = map.CaretX(upstream), right = map.CaretX(after);
            Check(right - left > 2, "The bidi boundary has two visual positions.");
            void Pointer(float x, UiPointerPhase phase)
            {
                UiPoint point = new(x, 6);
                field.OnPointerEvent(root.InputRouter, new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, phase, 0, true));
            }
            Pointer(left - .25f, UiPointerPhase.Down);
            int leftPixel = field.GetTextInputState().CaretRectangle.X;
            Check(field.Caret == upstream, "Click after the Latin character.");
            Pointer(right - .25f, UiPointerPhase.Move);
            Check(field.Caret == after && field.SelectionAnchor == upstream &&
                field.GetTextInputState().CaretRectangle.X > leftPixel, "Drag preserves both visual endpoints.");
            Pointer(right - .25f, UiPointerPhase.Up);
            field.SetSelection(after, after);
            root.KeyDown(KeyCode.Left);
            Check(field.CursorIndex == 2, "Left moves through the visually adjacent Hebrew grapheme.");
            root.KeyDown(KeyCode.Right);
            Check(field.Caret == after, "Right returns to the same side of the bidi boundary.");
        }
        field.Text = "甲乙丙丁";
        float firstLineWidth = font.StringWidth("甲乙");
        field.Arrange(new(0, 0, firstLineWidth + 1, font.LayoutHeight * 2));
        var endOfFirstLine = new TextCaret(2, TextAffinity.Upstream);
        var startOfNextLine = new TextCaret(2);
        field.SetSelection(endOfFirstLine, endOfFirstLine);
        var upstreamRect = field.GetTextInputState().CaretRectangle;
        Check(upstreamRect.X == (int)firstLineWidth && upstreamRect.Y == 0, "An upstream caret stays at the end of the first wrapped line.");
        field.SetSelection(startOfNextLine, startOfNextLine);
        var downstreamRect = field.GetTextInputState().CaretRectangle;
        Check(downstreamRect.X == 0 && downstreamRect.Y == (int)font.LayoutHeight, "The same offset with downstream affinity starts the next line.");
        root.KeyDown(KeyCode.Left);
        Check(field.Caret == endOfFirstLine && field.GetTextInputState().CaretRectangle == upstreamRect, "Left crosses back to the upstream caret.");
        UiPoint nextLine = new(0, downstreamRect.Y + 1);
        field.OnPointerEvent(root.InputRouter, new(UiPointerKind.Mouse, 0, nextLine, nextLine, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
        Check(field.Caret == startOfNextLine && field.GetTextInputState().CaretRectangle == downstreamRect, "Pointer hit testing selects the downstream caret on the second line.");
        field.Text = "";
        field.CommitTextInput("第一段\r\n第二段很长\r第三段");
        string original = field.Text;
        Check(original == "第一段\n第二段很长\n第三段", "Paste preserves real paragraphs.");
        field.Arrange(new(0, 0, 34, 36));
        field.SetSelection(2, 8);
        field.ApplyTextComposition(new("pin", 3, 0));
        root.KeyDown(KeyCode.Return);
        Check(field.Text == original && field.SelectionStart == 2, "Confirming an IME candidate cannot insert an extra newline.");
        field.ApplyTextComposition(new("", 0, 0));
        field.CommitTextInput("拼");
        Check(field.Text == original[..2] + "拼" + original[8..], "Committed composition replaces the selection once.");
        Check(field.Undo() && field.Text == original && field.CursorIndex == 8 && field.SelectionStart == 2, "Undo restores the exact multiline selection.");
        Check(field.Redo() && field.CursorIndex == 3, "Redo restores the accepted caret.");
        field.Text = "abcdef\nx\nabcdef";
        field.Arrange(new(0, 0, 160, 24));
        field.SetCursorIndex(4);
        root.KeyDown(KeyCode.Down);
        Check(field.CursorIndex == 8, "Vertical movement clamps on a short line.");
        root.KeyDown(KeyCode.Down);
        Check(field.CursorIndex == 13, "Preferred column survives a short line.");
        Check(field.GetTextInputState().CaretRectangle.Y < 24 && field.GetTextInputState().Multiline, "Keep caret visible to the native IME.");
        field.Arrange(new(0, 0, font.StringWidth("abc") + 0.1f, 48));
        field.SetCursorIndex(1);
        root.KeyDown(KeyCode.End);
        Check(field.CursorIndex > 1 && field.CursorIndex < 6, "End stops at a soft wrap.");
        int before = field.CursorIndex;
        int firstRowY = field.GetTextInputState().CaretRectangle.Y;
        root.KeyDown(KeyCode.Right);
        Check(field.CursorIndex == before && field.GetTextInputState().CaretRectangle.Y > firstRowY, "Right crosses a soft wrap at the shared text offset.");
        root.KeyDown(KeyCode.Left);
        Check(field.CursorIndex == before && field.GetTextInputState().CaretRectangle.Y == firstRowY, "Left restores the previous visual line.");
        root.KeyDown(KeyCode.Left);
        Check(field.CursorIndex < before, "Another Left advances through the previous line.");
        root.KeyDown(KeyCode.End);
        root.KeyDown(KeyCode.Return);
        root.KeyChar(new('\r'));
        root.KeyUp(KeyCode.Return);
        Check(field.Text.Length == "abcdef\nx\nabcdef".Length + 1 && field.Text[before] == '\n', "One Return generates one line break.");
        field.SetText("", false);
        field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, 0, "ab\r\ncd", 4, 4));
        Check(field.CursorIndex == 3 && field.Text == "ab\ncd", "Native CRLF selection maps into normalized text.");
        field.SetSelection(1, 4);
        var g = app.Render.CreateGraphics();
        try
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            field.DrawTree(g);
            driver.EndFrame();
        }
        finally { g.PrepareForReuse(); }
        field.Text = "a👩‍💻b";
        field.SetCursorIndex(field.Text.Length - 1);
        root.KeyDown(KeyCode.Back);
        Check(field.Text == "ab", "Backspace removes a complete grapheme.");
        field.Text = "";
        field.Arrange(new(0, 0, 160, font.LayoutHeight * 3));
        field.ApplyTextComposition(new("甲\r\n乙丙", 4, 0));
        var compositionCaret = field.GetTextInputState().CaretRectangle;
        Check(compositionCaret.X == font.StringWidth("乙") && compositionCaret.Y == (int)font.LayoutHeight,
            "Native composition offsets follow normalization of CRLF.");
        field.ApplyTextComposition(new("", 0, 0));
        field.Text = "甲\u2028乙";
        field.PasswordChar = '*';
        field.SetCursorIndex(field.Text.Length);
        Check(field.GetTextInputState().CaretRectangle.Y == (int)font.LayoutHeight, "Password masking preserves a hard break.");
        field.PasswordChar = '\0';
        field.Multiline = false;
        Check(field.Text == "甲" && !field.GetTextInputState().Multiline, "Turning off multiline keeps the first paragraph.");
        field.PasswordChar = '*';
        field.Text = "👩‍💻X";
        field.SetCursorIndex("👩‍💻".Length);
        Check(field.GetTextInputState().CaretRectangle.X == (int)font.LayoutText("*").Width, "One source grapheme paints one password mask.");
        field.Multiline = true;
        field.Arrange(new(0, 0, font.LayoutText("*").Width + .1f, 160));
        field.SetCursorIndex(0);
        root.KeyDown(KeyCode.Down);
        Check(field.CursorIndex == "👩‍💻".Length && field.GetTextInputState().CaretRectangle.Y == (int)font.LayoutHeight,
            "Moving down one masked row lands after the whole emoji.");
        field.Multiline = false;
        field.PasswordChar = '\0';
        field.Arrange(new(0, 0, 160, font.LayoutHeight * 3));
        var clipboard = new TestKeyboard();
        field.RootServices = app.UI.Services;
        field.Services.TextInput = clipboard;
        field.Services.KeyDown[(int)KeyCode.Control] = true;
        foreach (string separator in new[] { "\r", "\n", "\r\n", "\u0085", "\u2028", "\u2029", "\v", "\f" })
        {
            string value = "甲" + separator + "乙";
            field.Text = value;
            Check(field.Text == "甲", "Programmatic assignment keeps the first paragraph.");
            field.Text = "";
            field.CommitTextInput(value);
            Check(field.Text == "甲", "Native commit keeps the first paragraph.");
            field.Text = "";
            field.ApplyTextComposition(new(value, value.Length, 0));
            Check(field.IsComposing && field.GetTextInputState().CaretRectangle.X == font.StringWidth("甲"),
                "Native composition keeps the first paragraph and clamps its caret.");
            field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, 0, value, value.Length, value.Length));
            Check(field.Text == "甲" && field.CursorIndex == 1, "Native replacement maps the caret to the retained paragraph.");
            field.Text = "";
            clipboard.SetClipboardText(value);
            root.KeyDown((KeyCode)'V');
            Check(field.Text == "甲", "Clipboard insertion keeps the first paragraph.");
        }
        field.Services.KeyDown[(int)KeyCode.Control] = false;
    }

    internal static void CompositionGraphemes()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(128, 64);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var g = image.GetGraphics(app.Render);
        try
        {
            foreach (bool multiline in new[] { false, true })
            {
                var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = multiline,
                    Padding = UiThickness.Zero, CursorColor = new(255, 0, 255) };
                field.Arrange(new(0, 0, image.Width, image.Height));
                var root = new UiRoot(field);
                root.InputRouter.SetFocus(field);
                const string composed = "Ae\u0301Z";
                var expected = font.LayoutText(composed).GetCaretPosition(new(3));
                foreach (var (text, caret, preedit, preeditCaret) in new[] { ("AZ", 1, "e\u0301", 1), ("AeZ", 2, "\u0301", 0) })
                {
                    field.Text = text;
                    field.SetCursorIndex(caret);
                    field.ApplyTextComposition(new(preedit, preeditCaret, 0));
                    var rect = keyboard.State.CaretRectangle;
                    Check(rect.X == (int)MathF.Floor(expected.X) && keyboard.State.Text == text && field.CursorIndex == caret,
                        $"The preedit caret follows the composed grapheme (multiline={multiline}): expected x={expected.X}, got {rect.X}.");
                    field.CommitTextInput(preedit);
                    Check(field.Text == composed && field.CursorIndex == 3 && keyboard.State.CaretRectangle == rect,
                        "Committing the preedit keeps the caret on the same rendered grapheme edge.");
                }

                field.Text = "AeZ";
                field.SetCursorIndex(2);
                field.PasswordChar = '*';
                int[] Draw(int selection)
                {
                    field.ApplyTextComposition(new("\u0301", 0, selection));
                    g.Clear(Color.Black);
                    field.DrawTree(g);
                    return driver.ReadArgb(image);
                }
                var plain = Draw(0);
                var selected = Draw(1);
                float maskAdvance = font.MeasureTextWidth("*");
                int y = multiline ? (int)font.LayoutHeight - 3 : image.Height - 3;
                for (int i = 0; i < 3; i++)
                {
                    int pixel = y * image.Width + (int)((i + .5f) * maskAdvance);
                    Check((selected[pixel] != plain[pixel]) == (i == 1),
                        $"A combined preedit highlights only its owning mask grapheme (multiline={multiline}, cell={i}).");
                }
                root.InputRouter.SetFocus(null);
            }
        }
        finally { g.PrepareForReuse(); }
    }

    internal static void ReflowWhenSharedFontChanges()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var emphasis = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(256, 240);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var panel = new UiStackPanelNode { RootServices = app.UI.Services, Orientation = UiOrientation.Vertical, Layout = UiLayoutSpec.Fill() };
        var label = panel.Add(new UiLabelNode { Font = font, Text = "A甲", Layout = new() });
        var vertical = panel.Add(new UiLabelNode { Font = font, Text = "甲乙", Layout = new(), VerticalColumns = VerticalColumnOrder.RightToLeft });
        var button = panel.Add(new UiButtonNode { Font = font, Text = "A甲", Layout = new(), Enabled = false });
        var markdown = panel.Add(new UiMarkdownNode { Style = new() { Font = font, StrongFont = emphasis }, Markdown = "**甲乙**" });
        var field = panel.Add(new UiTextInputNode { Font = font, Text = "A甲", Layout = new(), Padding = UiThickness.Zero });
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(image.Width, image.Height);
        root.InputRouter.SetFocus(field);
        field.SetCursorIndex(2);
        var originalCaret = keyboard.State.CaretRectangle;
        float originalButtonWidth = button.Bounds.Width;
        var graphics = image.GetGraphics(app.Render);

        try
        {
            font.ScaleX = 1.5f;
            font.ScaleY = 1.5f;
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            Check(driver.ReadArgb(image).Any(pixel => pixel != 0), "Reflow must paint the editor.");
            var horizontal = font.LayoutText(label.Text);
            var column = font.LayoutVerticalText(vertical.Text);
            Check(label.Bounds.Width == horizontal.Width && label.Bounds.Height == horizontal.Height &&
                vertical.Bounds.Width == column.Width && vertical.Bounds.Height == column.Height && button.Bounds.Width > originalButtonWidth,
                "Drawing a root remeasures horizontal, vertical and disabled controls that share a changed font.");
            Check(keyboard.State.CaretRectangle == field.GetTextInputState().CaretRectangle &&
                keyboard.State.CaretRectangle.X > originalCaret.X && keyboard.State.CaretRectangle.Y > originalCaret.Y,
                "The same reflow publishes the arranged input and caret geometry to the native session.");

            float markdownHeight = markdown.Bounds.Height;
            var previousCaret = keyboard.State.CaretRectangle;
            emphasis.ScaleY = 2.5f;
            root.Update();
            Check(markdown.Bounds.Height > markdownHeight && keyboard.State.CaretRectangle.Y > previousCaret.Y &&
                keyboard.State.CaretRectangle == field.GetTextInputState().CaretRectangle,
                "Changing a Markdown style font reflows the document and the controls arranged below it.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }
    }

    internal static void ReflowWhenDictionaryContextChanges()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var resources = new ResourceManager();
        using var image = driver.CreateRenderTarget(300, 174);
        app.Resize(image.Width, image.Height, image.Width, image.Height);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        const string text = "ภาษาไทย";
        var segmented = font.DictionaryBreaks;
        var joined = FontFixture.MountThaiDictionary(resources, text);
        font.DictionaryBreaks = null;
        app.UI.Services.DictionaryBreaks = joined;
        float width = font.MeasureTextWidth(text[..5]) + .1f;
        float height = font.MeasureVerticalText(text[..5]).Y + .1f;
        var panel = new UiNode { RootServices = app.UI.Services, Layout = UiLayoutSpec.Fill() };
        var label = panel.Add(new UiLabelNode { Font = font, Text = text, Wrapping = UiTextWrapping.Wrap,
            Layout = UiLayoutSpec.Absolute(0, 0, width, 50) });
        var vertical = panel.Add(new UiLabelNode { Font = font, Text = text, VerticalColumns = VerticalColumnOrder.RightToLeft,
            Layout = UiLayoutSpec.Absolute(150, 0, 110, height) });
        var markdown = panel.Add(new UiMarkdownNode { Font = font, Markdown = "ภาษา[ไทย](#thai)",
            Layout = UiLayoutSpec.Absolute(0, 50, width, 55) });
        var field = panel.Add(new UiTextInputNode { Font = font, Text = text, Multiline = true, Padding = UiThickness.Zero,
            Layout = UiLayoutSpec.Absolute(0, 110, width, 55) });
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(image.Width, image.Height);
        root.InputRouter.SetFocus(field);
        field.SetCursorIndex(4);
        var startCaret = keyboard.State.CaretRectangle;
        var link = markdown.Children.Single();
        var startLink = FindLink();
        var startLine = label.BuildLayout(width);
        var startColumn = vertical.BuildVerticalLayout(font, height, vertical.VerticalColumns.Value);
        Check(startLine.Lines[0].Length == 5 && startLink.Y < 50 + font.LayoutHeight,
            "The initial horizontal wrap and link use the root dictionary.");

        var g = image.GetGraphics(app.Render);
        try
        {
            int[] original = Draw();
            app.UI.Services.DictionaryBreaks = segmented;
            root.Update();
            var movedLink = FindLink();
            var currentCaret = keyboard.State.CaretRectangle;
            Check(label.BuildLayout(width).Lines[0].Length == 4 && movedLink.Y > startLink.Y &&
                markdown.HitTest(startLink) != link && currentCaret.Y > startCaret.Y &&
                currentCaret == field.GetTextInputState().CaretRectangle,
                "A root dictionary change moves the horizontal word, link hit and native caret before drawing.");
            Check(startColumn.Layers[0].Lines[0].End == 5 &&
                vertical.BuildVerticalLayout(font, height, vertical.VerticalColumns.Value).Layers[0].Lines[0].End == 4,
                "The vertical label uses the same root dictionary for measuring and drawing columns.");
            Check(!Draw().SequenceEqual(original), "Painting uses the new text geometry.");
            app.UI.Services.DictionaryBreaks = joined;
            Check(Draw().SequenceEqual(original) && FindLink() == startLink && keyboard.State.CaretRectangle == startCaret,
                "Switching back restores the original pixels, link hit and native caret.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            g.PrepareForReuse();
        }

        int[] Draw()
        {
            g.Clear(Color.Transparent);
            root.Draw(g);
            return driver.ReadArgb(image);
        }

        UiPoint FindLink()
        {
            var bounds = markdown.GetAbsoluteBounds();
            for (float y = bounds.Top + .5f; y < bounds.Bottom; y++)
            for (float x = bounds.Left + .5f; x < bounds.Right; x++)
            {
                UiPoint point = new(x, y);
                if (markdown.HitTest(point) == link) return point;
            }
            throw new InvalidOperationException("The Markdown link has no visible hit area.");
        }
    }

    internal static void NativeCaretFollowsRootOrigin()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(240, 180);
        app.Resize(image.Width, image.Height, image.Width, image.Height);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var panel = new UiNode { Layout = UiLayoutSpec.Fill() };
        var field = panel.Add(new UiTextInputNode
        {
            Font = font, Text = "A甲", Layout = UiLayoutSpec.Absolute(8, 10, 110, 40),
            Padding = new UiThickness(5), CursorColor = new Color(255, 0, 255)
        });
        var root = new UiRoot(panel) { DrawWithManager = true, AutoUpdateViewportFromScreen = false };
        var host = new FPoint(13, 11);
        root.BindHost(() => host, null, null, null);
        using var handle = app.UI.AddRoot(root);
        root.UpdateViewport(21, 17, 140, 90);
        root.InputRouter.SetFocus(field);
        var graphics = image.GetGraphics(app.Render);

        try
        {
            foreach (bool multiline in new[] { false, true })
            {
                field.Multiline = multiline;
                field.SetCursorIndex(1);
                graphics.Clear(Color.Black);
                app.UI.Draw(graphics);
                var before = keyboard.State.CaretRectangle;
                Check(keyboard.State.ControlRectangle == new TextInputRectangle(42, 38, 110, 40) && PaintsCaret(before),
                    "The native editor receives the painted caret and bounds at the combined host and viewport origin.");

                host = new FPoint(29, 35);
                graphics.Clear(Color.Black);
                app.UI.Draw(graphics);
                var moved = keyboard.State.CaretRectangle;
                Check(moved.X == before.X + 16 && moved.Y == before.Y + 24 && PaintsCaret(moved),
                    "Moving a focused host republishes the translated caret without requiring an edit.");

                field.SetCursorIndex(0);
                int pointerY = moved.Y + moved.Height / 2;
                Check(app.UI.HandleMouseDown(moved.X + 1, pointerY, 1) && field.CursorIndex == 1,
                    "The painted native caret position also hits the same text boundary.");
                app.UI.HandleMouseUp(moved.X + 1, pointerY, 1);
                host = new FPoint(13, 11);
            }
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }

        bool PaintsCaret(TextInputRectangle caret) =>
            (driver.ReadArgb(image)[(caret.Y + caret.Height / 2) * image.Width + caret.X] & 0xffffff) == 0xff00ff;
    }

    internal static void NativeCaretFollowsKeyboardAvoidance()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(240, 180);
        app.Resize(image.Width, image.Height, image.Width, image.Height);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var panel = new UiNode { Layout = UiLayoutSpec.Fill() };
        var field = panel.Add(new UiTextInputNode
        {
            Font = font, Text = "A甲", Layout = UiLayoutSpec.Absolute(8, 40, 110, 32),
            Padding = new UiThickness(4), CursorColor = new Color(255, 0, 255), Multiline = true
        });
        var root = new UiRoot(panel) { DrawWithManager = true, AutoUpdateViewportFromScreen = false };
        var host = new FPoint(9, 70);
        root.BindHost(() => host, null, null, null);
        using var handle = app.UI.AddRoot(root);
        root.UpdateViewport(11, 6, 120, 100);
        root.InputRouter.SetFocus(field);
        field.SetCursorIndex(1);
        var graphics = image.GetGraphics(app.Render);

        try
        {
            CheckFrame(116);
            keyboard.VirtualKeyboardHeight = 60;
            root.Update();
            var raised = CheckFrame(72);

            field.SetCursorIndex(0);
            int pointerY = raised.Y + raised.Height / 2;
            Check(app.UI.HitTestFocusedTextInput(raised.X, pointerY) && !app.UI.HitTestFocusedTextInput(raised.X, 120),
                "The browser keyboard hit test tracks the shifted control, leaving its old bounds inactive.");
            Check(app.UI.HandleMouseDown(raised.X + 1, pointerY, 1) && field.CursorIndex == 1,
                "Pointer hit testing follows the caret moved above the virtual keyboard.");
            app.UI.HandleMouseUp(raised.X + 1, pointerY, 1);

            keyboard.VirtualKeyboardHeight = 0;
            root.Update();
            CheckFrame(116);

            host = new FPoint(9, 0);
            keyboard.VirtualKeyboardHeight = 60;
            root.Update();
            CheckFrame(46);
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }

        TextInputRectangle CheckFrame(int expectedTop)
        {
            graphics.Clear(Color.Black);
            app.UI.Draw(graphics);
            var caret = keyboard.State.CaretRectangle;
            Check(keyboard.State.ControlRectangle == new TextInputRectangle(28, expectedTop, 110, 32) &&
                (driver.ReadArgb(image)[(caret.Y + caret.Height / 2) * image.Width + caret.X] & 0xffffff) == 0xff00ff,
                $"The native control and caret follow the painted editor at screen Y={expectedTop}.");
            return caret;
        }
    }

    internal static void LocalKeyboardAvoidance()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost(320, 240));
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var page = new UiPanelNode();
        var header = page.Add(new UiPanelNode { Layout = UiLayoutSpec.Top(0, 0, 0, 40) });
        var form = page.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Stretch(0, 40, 0, 0) });
        var last = form.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Absolute(12, 160, 160, 32) });
        using var handle = app.UI.AddRoot(page);
        var root = handle.Root;
        root.Update();
        root.InputRouter.SetFocus(last);

        void Frame(int height, int expectedY)
        {
            keyboard.VirtualKeyboardHeight = height;
            for (int i = 0; i < 3; i++)
            {
                root.Update();
                var rect = keyboard.State.ControlRectangle;
                Check(rect.Y == expectedY && header.LocalToScreen(UiPoint.Zero).Y == 0,
                    $"Expected field Y={expectedY} with a fixed header, got {rect.Y} and {header.LocalToScreen(UiPoint.Zero).Y}.");
                Check(app.UI.HitTestFocusedTextInput(rect.X + 4, rect.Y + 4), "Hit testing must follow the local keyboard offset.");
            }
        }

        Frame(80, 112);
        Check(form.ScrollY == 88 && form.Bounds.Height == 200 && form.ViewportSize.Height < 200,
            "A form with no initial scroll range must temporarily expose the bottom row.");
        Frame(40, 152);
        Frame(0, 200);
        Check(form.ScrollY == 0 && form.ViewportSize.Height == 200, "Dismissing the keyboard must restore the scroll range.");
        form.Add(new UiPanelNode { Layout = UiLayoutSpec.Absolute(0, 300, 20, 40) });
        root.Update();
        form.SetScrollOffset(0, 24);
        Frame(80, 112);
        Frame(0, 176);
        Frame(80, 112);
        form.SetScrollOffset(0, 18);
        root.Update();
        Check(form.ScrollY == 18 && header.LocalToScreen(UiPoint.Zero).Y == 0,
            "The keyboard must not fight a user scrolling away from the current field.");
        form.SetScrollOffset(0, 96);
        Frame(0, 104);
        Check(form.ScrollY == 96, "Dismissing the keyboard must not undo a user's scroll.");

        var preview = form.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Absolute(0, 156, 264, 80) });
        var nested = preview.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Absolute(8, 74, 150, 32) });
        root.Update();
        root.InputRouter.SetFocus(nested, false);
        form.ScrollToTop();
        Frame(80, 112);
        Check(preview.ScrollY == 26 && form.ScrollY == 132, "Nested views must share the adjustment from inside out.");
        keyboard.VirtualKeyboardHeight = 0;
        root.Update();
        Check(preview.ScrollY == 0 && form.ScrollY == 0, "Both views must recover their independent scroll positions.");

        var layer = page.Add(new UiModalLayerNode());
        var dialog = new UiDialogNode { Layout = UiLayoutSpec.Absolute(12, 120, 260, 110) };
        var name = dialog.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Absolute(8, 62, 160, 32) });
        dialog.DefaultFocus = name;
        layer.PushModal(root.InputRouter, dialog);
        Frame(80, 112);
        Check(dialog.GetAbsoluteBounds().Y == 50 && dialog.Bounds.Y == 120 && layer.GetAbsoluteBounds().Y == 0,
            "The dialog moves independently of its scrim and authored layout.");
        Frame(0, 182);
        Frame(80, 112);
        layer.PopTopModal(root.InputRouter);
        Check(dialog.KeyboardOffsetY == 0, "A detached modal must not retain its old translation.");

        var scaled = page.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill(), ScalePivot = UiPoint.Zero, ScaleY = .5f });
        var popup = scaled.Add(new UiDialogNode { Layout = UiLayoutSpec.Absolute(8, 100, 240, 110) });
        var scaledField = popup.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Absolute(8, 48, 180, 40) });
        root.InputRouter.SetFocus(scaledField);
        Frame(160, 44);
        Frame(0, 74);
        page.RemoveChild(scaled);

        var bar = page.Add(new UiPanelNode { DockAboveKeyboard = true, Layout = UiLayoutSpec.Bottom(0, 0, 0, 48) });
        var message = bar.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Absolute(8, 8, 200, 32) });
        var send = bar.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(220, 8, 80, 32) });
        root.InputRouter.SetFocus(message);
        Frame(80, 120);
        Check(bar.GetAbsoluteBounds().Bottom == 160 && send.GetAbsoluteBounds().Top == 120,
            "The whole input bar, including the send button, must sit flush against the keyboard.");
        Frame(100, 100);
        root.InputRouter.SetFocus(null);
        root.Update();
        Check(bar.GetAbsoluteBounds().Bottom == 240, "Losing edit focus must release the bar even before a hide event.");

        root.InputRouter.SetFocus(last);
        var priorScroll = form.ScrollY;
        form.ScrollChanged += view =>
        {
            if (view.ScrollY > 0) handle.Dispose();
        };
        root.Update();
        Check(handle.IsDisposed && !keyboard.Enabled && form.ScrollY == priorScroll && form.ViewportSize.Height == 200,
            $"Removing a root during keyboard scrolling must restore it. Disposed={handle.IsDisposed}, active={keyboard.Enabled}, scroll={form.ScrollY} (was {priorScroll}), height={form.ViewportSize.Height}.");
    }

    internal static void TallEditorAvoidsKeyboard()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        app.Resize(480, 360, 240, 180);
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var panel = new UiPanelNode();
        var field = panel.Add(new UiTextInputNode
        {
            Font = font, Multiline = true, Text = "a\nb\nc\nd\ne\nf\ng", Layout = UiLayoutSpec.Absolute(10, 20, 200, 150)
        });
        using var handle = app.UI.AddRoot(panel);
        var root = handle.Root;
        root.Update();
        root.InputRouter.SetFocus(field);
        field.SetCursorIndex(field.Text.Length);
        var initial = keyboard.State.CaretRectangle;
        foreach (int height in new[] { 180, 240, 160 })
        {
            keyboard.VirtualKeyboardHeight = height;
            root.Update();
            var rect = keyboard.State.CaretRectangle;
            Check(rect.Y >= 0 && rect.Y + rect.Height <= 360 - height, "The active line is covered by a resized IME.");
            root.Update();
            Check(rect == keyboard.State.CaretRectangle, "Keyboard offsets accumulated on successive frames.");
        }
        field.SetCursorIndex(0);
        root.Update();
        Check(keyboard.State.ControlRectangle.Y == 40, "Moving back to the visible first line restores the original origin.");
        const string preedit = "a\nb\nc\nd\ne\nf";
        field.ApplyTextComposition(new(preedit, preedit.Length, 0));
        root.Update();
        var preview = keyboard.State.CaretRectangle;
        Check(keyboard.State.IsComposing && preview.Y >= 0 && preview.Y + preview.Height <= 200,
            "The preview caret must be visible even when the committed selection is at the top.");
        field.ApplyTextComposition(new("", 0, 0));
        field.SetCursorIndex(field.Text.Length);
        root.Update();
        keyboard.VirtualKeyboardHeight = 0;
        root.Update();
        Check(keyboard.State.CaretRectangle == initial, "Dismissing the IME must restore native caret coordinates.");

        app.Scale = new(WindEngine.Display.ScreenScaleMode.Fit);
        app.Resize(480, 600, 240, 180);
        keyboard.VirtualKeyboardHeight = 120;
        root.Update();
        Check(keyboard.State.ControlRectangle.Y == 160, "A keyboard covering only the bottom bar must not shift the editor.");
    }

    internal static void NativeCaretFollowsScreenScale()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        app.Resize(240, 180, 240, 180, UiThickness.Zero);
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(140, 90);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = "A甲", Padding = new(5) };
        var root = new UiRoot(field) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(image.Width, image.Height);
        root.InputRouter.SetFocus(field);
        var logicalBounds = field.Bounds;
        var original = keyboard.State.CaretRectangle;
        var graphics = image.GetGraphics(app.Render);

        try
        {
            app.Resize(480, 360, 240, 180, UiThickness.Zero);
            root.Update();
            var scaled = new TextInputRectangle(original.X * 2, original.Y * 2, original.Width * 2, original.Height * 2);
            Check(field.Bounds == logicalBounds && keyboard.State.CaretRectangle == scaled &&
                keyboard.State.ControlRectangle == new TextInputRectangle(0, 0, 280, 180),
                "Changing the drawable scale republishes the native rectangles without changing the logical editor.");

            app.Scale = new(WindEngine.Display.ScreenScaleMode.Expand, Offset: new(11, 17));
            app.Resize(480, 360, 240, 180);
            graphics.Clear(Color.Transparent);
            root.Draw(graphics);
            Check(driver.ReadArgb(image).Any(pixel => pixel != 0), "Reflow must paint the editor.");
            Check(field.Bounds == logicalBounds && keyboard.State.CaretRectangle == scaled with { X = scaled.X + 11, Y = scaled.Y + 17 } &&
                keyboard.State.ControlRectangle == new TextInputRectangle(11, 17, 280, 180),
                "Drawing at a new framebuffer origin translates both native rectangles while preserving logical layout.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }
    }

    internal static void NativeCaretFollowsAncestorScroll()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(140, 120);
        app.Resize(image.Width, image.Height, image.Width, image.Height);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var scroll = new UiScrollViewNode { Layout = UiLayoutSpec.Fill(), RootServices = app.UI.Services, BounceEnabled = false };
        var document = scroll.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(190, 190) });
        var field = document.Add(new UiTextInputNode
        {
            Layout = UiLayoutSpec.Absolute(38, 48, 88, 32), Font = font, Text = "A甲", CursorColor = new(255, 0, 255)
        });
        var root = new UiRoot(scroll) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(image.Width, image.Height);
        root.InputRouter.SetFocus(field);
        field.SetCursorIndex(1);
        var original = keyboard.State;
        var graphics = image.GetGraphics(app.Render);

        try
        {
            scroll.SetScrollOffset(12, 25);
            Check(!scroll.IsArrangeDirty, "Scrolling the ancestor translates the editor while keeping its arranged size.");
            root.Draw(graphics);
            CheckState(12, 25);
            var moved = keyboard.State.CaretRectangle;
            var centerY = moved.Y + moved.Height / 2;
            Check((driver.ReadArgb(image)[centerY * image.Width + moved.X] & 0xffffff) == 0xff00ff,
                "The reported native caret rectangle covers the painted caret.");

            field.SetCursorIndex(0);
            root.MouseDown(moved.X + 1, centerY, 0, 1);
            root.MouseUp(moved.X + 1, centerY, 0, 1);
            Check(field.CursorIndex == 1, "Pointer input at the translated caret hits the same text boundary.");

            scroll.SetScrollOffset(6, 10);
            root.Update();
            CheckState(6, 10);
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }

        void CheckState(int x, int y)
        {
            TextInputRectangle Translate(TextInputRectangle rectangle) => rectangle with { X = rectangle.X - x, Y = rectangle.Y - y };
            Check(keyboard.State.ControlRectangle == Translate(original.ControlRectangle) &&
                keyboard.State.CaretRectangle == Translate(original.CaretRectangle),
                "Scrolling republishes both native rectangles before the editor is drawn or updated.");
        }
    }

    internal static void LocalizedEditMenuFitsViewport()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(22);
        app.Localization.SetCulture("zh-TW");
        var panel = new UiPanelNode { RootServices = app.UI.Services };
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        var field = panel.Add(new UiTextInputNode { Font = font, Text = "hello world", Layout = UiLayoutSpec.Top(8, 104, 8, 40) });
        root.UpdateViewport(255, 300);
        root.Update();
        var router = root.InputRouter;
        var p = new UiPoint(22, 120);
        router.HandlePointer(new(UiPointerKind.Touch, 0, p, p, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
        router.UpdatePopups(double.PositiveInfinity);
        router.HandlePointer(new(UiPointerKind.Touch, 0, p, p, UiPointerButton.Primary, UiPointerPhase.Up, 0, true));
        var toolbar = panel.Children[^1].Children[^1];
        var buttons = toolbar.Children.OfType<UiButtonNode>().ToArray();
        Check(buttons.Select(b => b.Text).SequenceEqual(["全選", "剪下", "複製", "貼上"]), "A fresh menu follows the language selected in Localization.");

        app.Localization.SetCulture("hu");
        root.Update();
        Check(buttons[0].Text == "Az összes kijelölése", "An open editor menu refreshes when the game language changes.");
        Check(buttons.Select(b => b.Bounds.Y).Distinct().Count() > 1, "Longer labels wrap into touch rows.");
        foreach (var b in buttons)
        {
            var bounds = b.GetAbsoluteBounds();
            Check(bounds.Left >= 0 && bounds.Right <= 255.01f && bounds.Top >= 0 && bounds.Bottom <= 300.01f,
                "Every button remains inside the viewport.");
        }
        Check(field.HasEditSelection && router.FocusedNode == field, "Language and toolbar changes preserve the editing target.");
    }

    internal static void EditMenuFollowsInputOnTheSameDevice()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        // No system clipboard provider: e.g. a controller-only host.
        app.UI.Services.TextInput = null;
        var panel = new UiPanelNode { RootServices = app.UI.Services };
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        var from = panel.Add(new UiTextInputNode { Font = font, Text = "hello world", Layout = UiLayoutSpec.Top(12, 74, 12, 40) });
        var to = panel.Add(new UiTextInputNode { Font = font, Layout = UiLayoutSpec.Top(12, 170, 12, 40) });
        root.UpdateViewport(360, 260);
        root.Update();
        var router = root.InputRouter;
        var p = new UiPoint(24, 92);

        Send(UiPointerKind.Touch, UiPointerPhase.Down, UiPointerButton.Primary);
        router.UpdatePopups(double.PositiveInfinity);
        Send(UiPointerKind.Touch, UiPointerPhase.Up, UiPointerButton.Primary);
        Check(panel.Children[^1].Children.Count(n => n.Visible) == 3, "Touch shows both handles.");
        Send(UiPointerKind.Mouse, UiPointerPhase.Down, UiPointerButton.Secondary);
        Send(UiPointerKind.Mouse, UiPointerPhase.Up, UiPointerButton.Secondary);
        Check(panel.Children[^1].Children.Count(n => n.Visible) == 1, "The very same root switches to the mouse layout.");

        router.HandleKeyDown(KeyCode.Escape);
        Send(UiPointerKind.Touch, UiPointerPhase.Down, UiPointerButton.Primary);
        Send(UiPointerKind.Mouse, UiPointerPhase.Down, UiPointerButton.Secondary);
        router.UpdatePopups(double.PositiveInfinity);
        Send(UiPointerKind.Mouse, UiPointerPhase.Up, UiPointerButton.Secondary);
        Send(UiPointerKind.Touch, UiPointerPhase.Up, UiPointerButton.Primary);
        Check(panel.Children[^1].Children.Count(n => n.Visible) == 1, "A mouse click invalidates a pending touch hold.");

        router.HandleKeyDown(KeyCode.Escape);
        router.SetFocus(from);
        from.SetSelection(0, 5);
        Check(router.HandleCommand(UiCommand.ContextMenu), "Controller can open the edit menu.");
        router.HandleCommand(UiCommand.MoveDown); // Cut
        router.HandleCommand(UiCommand.MoveDown); // Copy
        router.HandleCommand(UiCommand.Activate);
        Check(router.FocusedNode == from && from.Text == "hello world", "Copy preserves the editor reference and committed text.");

        router.SetFocus(to);
        router.HandleCommand(UiCommand.ContextMenu);
        router.HandleCommand(UiCommand.Activate); // Paste is the only available command.
        Check(to.Text == "hello", "App-local clipboard works across fields when there is no system clipboard.");

        void Send(UiPointerKind kind, UiPointerPhase phase, UiPointerButton button) =>
            router.HandlePointer(new(kind, 0, p, p, button, phase, 0, true));
    }

    internal static void MenuPasteWaitsForClipboard()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new DeferredPaste();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = "abc" };
        var root = new UiRoot(field) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(240, 48);
        root.InputRouter.SetFocus(field);
        field.SetSelection(1, 2);
        field.ExecuteEditCommand(UiTextInputNode.EditCommand.Paste);
        keyboard.Read.SetResult(null);
        root.Update();
        Check(field.Text == "abc" && field.SelectionStart == 1 && field.CursorIndex == 2, "Denied paste preserves the selection.");

        field.ExecuteEditCommand(UiTextInputNode.EditCommand.Paste);
        field.SetSelection(0, 0);
        field.SetSelection(1, 2);
        keyboard.Read.SetResult("stale");
        root.Update();
        Check(field.Text == "abc", "Returning to the old selection does not revive an old paste.");

        field.ExecuteEditCommand(UiTextInputNode.EditCommand.Paste);
        keyboard.Read.SetResult("X");
        root.Update();
        Check(field.Text == "aXc" && field.Undo() && field.Text == "abc", "A successful paste replaces the range in one undo.");
    }

    private sealed class DeferredPaste : TestKeyboard, IAsyncClipboardReader
    {
        internal TaskCompletionSource<string> Read;
        public Task<string> TryGetClipboardTextAsync() => (Read = new()).Task;
    }

    internal static void TextEditMenu()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var panel = new UiPanelNode { RootServices = app.UI.Services };
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        var field = panel.Add(new UiTextInputNode { Font = font, Text = "hello world", Layout = UiLayoutSpec.Top(12, 74, 12, 40) });
        root.UpdateViewport(360, 220);
        root.Update();
        var router = root.InputRouter;
        router.SetFocus(field);
        field.SetSelection(0, 5);
        var word = new UiPoint(24, 92);
        Click(UiPointerKind.Mouse, UiPointerButton.Secondary, word);
        Check(field.SelectionStart == 0 && field.CursorIndex == 5 && router.FocusedNode == field && keyboard.Enabled,
            "A right click in the selection preserves it and keeps the native editor active.");
        Click(UiPointerKind.Mouse, UiPointerButton.Primary, Center(Button("Copy")));
        Check(keyboard.GetClipboardText() == "hello" && panel.Children.Count == 1, "Copy uses the clipboard and closes the menu.");

        Click(UiPointerKind.Mouse, UiPointerButton.Secondary, word);
        Click(UiPointerKind.Mouse, UiPointerButton.Primary, Center(Button("Cut")));
        Check(field.Text == " world" && keyboard.GetClipboardText() == "hello", "Cut edits the selected range.");
        Click(UiPointerKind.Mouse, UiPointerButton.Secondary, new UiPoint(14, 92));
        Click(UiPointerKind.Mouse, UiPointerButton.Primary, Center(Button("Paste")));
        Check(field.Text == "hello world", "Paste inserts system clipboard text at the caret.");

        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Down, word);
        router.UpdatePopups(double.PositiveInfinity);
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Up, word);
        Check(field.SelectionStart == 0 && field.CursorIndex == 5, "Long press selects the word, not the entire field.");
        var popup = panel.Children.Last();
        Check(popup.Children.Count(child => child.Visible) == 3, "Long press exposes both selection handles and the toolbar.");
        var rightHandle = popup.Children[1];
        var handlePoint = Center(rightHandle);
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Down, handlePoint);
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Move, new(270, handlePoint.Y));
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Up, new(270, handlePoint.Y));
        router.Update();
        Check(field.SelectionStart == 0 && field.CursorIndex == field.Text.Length, "The end handle expands the selection.");
        Click(UiPointerKind.Touch, UiPointerButton.Primary, Center(Button("Copy")));
        Check(keyboard.GetClipboardText() == "hello world" && router.FocusedNode == field, "Touch copy retains focus.");

        field.Text = "";
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Down, word);
        router.UpdatePopups(double.PositiveInfinity);
        Send(UiPointerKind.Touch, UiPointerButton.Primary, UiPointerPhase.Up, word);
        Check(!Button("Copy").Enabled && !Button("Cut").Enabled && Button("Paste").Enabled,
            "An empty field still offers Paste without enabling Cut or Copy.");
        Click(UiPointerKind.Touch, UiPointerButton.Primary, Center(Button("Paste")));
        Check(field.Text == "hello world", "Touch Paste works into an empty field.");

        Click(UiPointerKind.Mouse, UiPointerButton.Secondary, new UiPoint(344, 109));
        var menu = Button("Paste").Parent.GetAbsoluteBounds();
        Check(menu.Left >= 0 && menu.Right <= 360 && menu.Top >= 0 && menu.Bottom <= 220,
            "The mouse menu fits inside the viewport near the lower right corner.");
        router.HandleKeyDown(KeyCode.Escape);
        Check(panel.Children.Count == 1 && router.FocusedNode == field, "Escape dismisses without changing focus.");

        UiButtonNode Button(string label) => panel.Children.Last().Children.Last().Children.OfType<UiButtonNode>().Single(x => x.Text == label);
        static UiPoint Center(UiNode node) { var b = node.GetAbsoluteBounds(); return new(b.X + b.Width / 2, b.Y + b.Height / 2); }
        void Send(UiPointerKind kind, UiPointerButton button, UiPointerPhase phase, UiPoint p) =>
            router.HandlePointer(new(kind, 0, p, p, button, phase, 0, true));
        void Click(UiPointerKind kind, UiPointerButton button, UiPoint p)
        {
            Send(kind, button, UiPointerPhase.Down, p);
            Send(kind, button, UiPointerPhase.Up, p);
        }
    }

    internal static void TextEditMenuAfterTouchDrag()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var panel = new UiPanelNode { RootServices = app.UI.Services };
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        var field = panel.Add(new UiTextInputNode { Font = font, Text = "hello world", Layout = UiLayoutSpec.Top(12, 74, 12, 40) });
        root.UpdateViewport(360, 220);
        root.Update();
        var router = root.InputRouter;
        var a = new UiPoint(22, 92);
        var b = new UiPoint(103, 92);

        Send(UiPointerKind.Touch, UiPointerPhase.Down, a);
        Send(UiPointerKind.Touch, UiPointerPhase.Move, b);
        router.UpdatePopups(double.PositiveInfinity);
        var (anchor, caret) = (field.SelectionAnchor, field.Caret);
        Check(anchor.Offset != caret.Offset && panel.Children.Count == 1, "Touch drag selects without opening a menu before release.");
        Send(UiPointerKind.Touch, UiPointerPhase.Up, b);
        Check(field.SelectionAnchor == anchor && field.Caret == caret, "Release preserves both endpoints of the dragged selection.");
        Check(panel.Children[^1].Children.Count(child => child.Visible) == 3,
            "Direct touch drag opens the toolbar and both handles without a long press.");
        router.HandleKeyDown(KeyCode.Escape);

        Send(UiPointerKind.Touch, UiPointerPhase.Down, b);
        Send(UiPointerKind.Touch, UiPointerPhase.Move, a);
        var (reverseAnchor, reverseCaret) = (field.SelectionAnchor, field.Caret);
        Check(reverseAnchor.Offset > reverseCaret.Offset, "The reversed drag keeps a backward selection.");
        Send(UiPointerKind.Touch, UiPointerPhase.Up, a);
        Check(field.SelectionAnchor == reverseAnchor && field.Caret == reverseCaret && panel.Children.Count == 2,
            "The toolbar also preserves the range in a backwards drag.");
        router.HandleKeyDown(KeyCode.Escape);

        Send(UiPointerKind.Touch, UiPointerPhase.Down, a);
        Send(UiPointerKind.Touch, UiPointerPhase.Move, b);
        Send(UiPointerKind.Touch, UiPointerPhase.Cancel, b);
        Check(panel.Children.Count == 1, "Cancelling a touch drag does not open the edit menu.");

        Send(UiPointerKind.Touch, UiPointerPhase.Down, a);
        Send(UiPointerKind.Touch, UiPointerPhase.Move, b);
        Send(UiPointerKind.Touch, UiPointerPhase.Move, a);
        Send(UiPointerKind.Touch, UiPointerPhase.Up, a);
        Check(field.SelectionStart == field.CursorIndex && panel.Children.Count == 1,
            "A drag that returns to its starting caret does not open the toolbar.");

        Send(UiPointerKind.Mouse, UiPointerPhase.Down, a);
        Send(UiPointerKind.Mouse, UiPointerPhase.Move, b);
        Send(UiPointerKind.Mouse, UiPointerPhase.Up, b);
        Check(field.SelectionStart != field.CursorIndex && panel.Children.Count == 1,
            "Mouse drag selects without opening the touch toolbar.");

        void Send(UiPointerKind kind, UiPointerPhase phase, UiPoint p) =>
            router.HandlePointer(new(kind, 0, p, p, UiPointerButton.Primary, phase, 0, true));
    }

    internal static void CutWaitsForClipboard()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new DeferredClipboard();
        app.UI.Services.TextInput = keyboard;
        const string text = "A甲👩‍💻Z";
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = text };
        var root = new UiRoot(field) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(180, 40);
        root.InputRouter.SetFocus(field);
        field.SetSelection(2, 7);
        var initial = keyboard.State;
        app.UI.Services.KeyDown[(int)KeyCode.Control] = true;
        try
        {
            StartCut();
            keyboard.Write.SetResult(false);
            root.Update();
            Check(field.Text == text && keyboard.State.CaretRectangle == initial.CaretRectangle &&
                field.SelectionStart == 2 && field.CursorIndex == 7 && !field.Undo(),
                "A denied clipboard write preserves the selected text, its caret and the undo history.");

            StartCut();
            var earlier = keyboard.Write;
            StartCut();
            earlier.SetResult(true);
            root.Update();
            keyboard.Write.SetResult(false);
            root.Update();
            Check(field.Text == text && field.SelectionStart == 2 && field.CursorIndex == 7,
                "Only the latest cut request can change the editor when clipboard writes overlap.");

            StartCut();
            keyboard.Write.SetResult(true);
            root.Update();
            Check(field.Text == "A甲Z" && keyboard.State.Text == field.Text && field.CursorIndex == 2 &&
                field.Undo() && field.Text == text && field.SelectionStart == 2 && field.CursorIndex == 7,
                "The successful write cuts one grapheme and restores the original selection in one undo.");

            StartCut();
            field.SetSelection(0, 1);
            field.SetSelection(2, 7);
            keyboard.Write.SetResult(true);
            root.Update();
            Check(field.Text == text && field.SelectionStart == 2 && field.CursorIndex == 7,
                "A completed clipboard request cannot delete a newer selection.");
        }
        finally
        {
            app.UI.Services.KeyDown[(int)KeyCode.Control] = false;
            root.InputRouter.SetFocus(null);
        }

        void StartCut()
        {
            Check(root.KeyDown((KeyCode)'X') && field.Text == text && field.SelectionStart == 2 && field.CursorIndex == 7 &&
                keyboard.RequestedText == "👩‍💻" && keyboard.Write is { Task.IsCompleted: false },
                "A deferred cut sends exactly the selected text and waits before deleting it.");
        }
    }

    internal static void HitClampedBreakMarker()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(120, 70);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        const string firstLine = "Aאב";
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true, Padding = UiThickness.Zero,
            Text = firstLine + "\nZ", FillColor = Color.Black, FocusColor = new(255, 0, 0), TextColor = Color.Transparent,
            CursorColor = Color.Transparent };
        var root = new UiRoot(field);
        int width = (int)MathF.Ceiling(font.LayoutText(firstLine).Width);
        root.UpdateViewport(width, image.Height);
        root.InputRouter.SetFocus(field);
        var graphics = image.GetGraphics(app.Render);
        try
        {
            int x = width - 3, y = 4;
            var textHit = font.LayoutText(field.Text, width).HitTestCaret(x, y);
            Check(textHit.Offset != firstLine.Length, "The visible marker is clamped on top of a different bidi edge.");
            int markerColor = 0;
            foreach (int start in new[] { firstLine.Length, 1 })
            {
                field.SetSelection(start, firstLine.Length + 1);
                graphics.Clear(Color.Black);
                field.DrawTree(graphics);
                int pixel = driver.ReadArgb(image)[y * image.Width + x];
                if (start == firstLine.Length) markerColor = pixel;
                Check((pixel >> 16 & 255) > 0 && pixel == markerColor,
                    "The clamped marker paints exactly once where it overlaps selected text.");

                root.MouseDown(x, y, 0, 1);
                root.MouseUp(x, y, 0, 1);
                Check(field.Caret == new TextCaret(firstLine.Length, TextAffinity.Upstream) &&
                    keyboard.State.SelectionAnchor == firstLine.Length && keyboard.State.SelectionCaret == firstLine.Length,
                    "Clicking the marked pixel hits the newline even when the adjacent text is also selected.");
            }

            root.MouseDown(x, y, 0, 1);
            root.MouseUp(x, y, 0, 1);
            Check(field.Caret == textHit, "With the marker gone, the same pixel hits the ordinary text edge.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }
    }

    internal static void PaintFractionalTextGeometry()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(96, 58);
        const string letters = "iiiiii";
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = letters, Padding = UiThickness.Zero,
            FillColor = Color.Black, FocusColor = new(255, 0, 0), TextColor = Color.Transparent, CursorColor = Color.Transparent };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        var g = image.GetGraphics(app.Render);
        try
        {
            var cell = font.GetTextHitMap(letters).Cells.Single(c => c.Start == 2);
            field.ScaleX = .8f / (cell.Right - cell.Left);
            field.Arrange(new(50.1f - field.ScaleX * cell.Left, 6, font.MeasureTextWidth(letters) + 12, 40));
            field.SetCursorIndex(2);
            int unselected = Pixel(50, 16);
            field.SetSelection(3, 2);
            Check(Pixel(50, 16) != unselected && Pixel(49, 16) == unselected,
                "A fractional selection paints the pixel inside its shaped bounds.");
            field.SelectionColor = Color.Transparent;
            Check(Pixel(50, 16) == unselected, "Selection color was ignored.");
            field.SelectionColor = new(255, 0, 0, 96);

            field.SetSelection(2, 3);
            field.CursorColor = new(0, 255, 0);
            int unmarked = Pixel(50, 44);
            field.ApplyTextComposition(new("i", 0, 0));
            Check(Pixel(50, 44) != unmarked && Pixel(49, 44) == unmarked,
                "A fractional IME underline paints the pixel inside the same shaped bounds.");
            field.ApplyTextComposition(new("", 0, 0));
            field.CursorColor = Color.Transparent;

            field.Text = "甲";
            field.Padding = new(20, 0);
            field.ScaleX = .1f;
            foreach (bool multiline in new[] { false, true })
            {
                field.Multiline = multiline;
                field.Arrange(new(30.1f, 6, 48, 40));
                field.SetCursorIndex(0);
                int left = Pixel(31, 16), inside = Pixel(32, 16), right = Pixel(33, 16);
                field.SetSelection(1, 0);
                Check(Pixel(32, 16) != inside && Pixel(31, 16) == left && Pixel(33, 16) == right,
                    $"A subpixel viewport clips selection to its visible content (multiline={multiline}).");
                var point = new UiPoint(32.5f, 16.5f);
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, point, point,
                    UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
                root.InputRouter.HandlePointer(new(UiPointerKind.Mouse, 0, point, point,
                    UiPointerButton.Primary, UiPointerPhase.Up, 0, true));
                Check(field.CursorIndex == 0 && field.SelectionStart == 0, "That same visible pixel hits the shaped character.");
            }
            field.ScaleX = 1;
            field.Multiline = false;
            field.Arrange(new(0, 0, 90, 40));
            field.CursorColor = Color.White;
            field.CaretBlinkInterval = TimeSpan.FromMilliseconds(500);
            field.UpdateTime(1);
            int shown = Pixel(20, 15);
            field.UpdateTime(1.6);
            Check(Pixel(20, 15) != shown, "The blink interval did not hide the caret.");
            field.CaretBlinkInterval = TimeSpan.Zero;
            Check(Pixel(20, 15) == shown, "Disabling blinking must restore a visible caret.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            g.PrepareForReuse();
        }

        int Pixel(int x, int y)
        {
            g.Clear(Color.Black);
            field.DrawTree(g);
            return driver.ReadArgb(image)[y * image.Width + x];
        }
    }

    internal static void PointerSelectionPreservesAnchorAndSource()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var services = app.UI.Services;
        var keyboard = new TestKeyboard();
        services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = services, Font = font, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.UpdateViewport(180, 90);
        foreach (bool multiline in new[] { false, true })
        {
            field.Multiline = multiline;
            field.Text = multiline ? "Aאב👩‍💻Z\ne\u0301dit" : "Aאב👩‍💻Z";
            root.InputRouter.SetFocus(field);
            var anchor = new TextCaret(1, TextAffinity.Upstream);
            var end = new UiPoint(170, (multiline ? font.LayoutHeight : 0) + 6);
            var start = new UiPoint(.1f, 6);
            var expected = new TextCaret(field.Text.Length, TextAffinity.Upstream);
            field.SetSelection(anchor, anchor);
            services.KeyDown[(int)KeyCode.Shift] = true;
            Click(end, UiPointerButton.Primary);
            services.KeyDown[(int)KeyCode.Shift] = false;
            var selection = keyboard.State;
            Check(field.SelectionAnchor == anchor && field.Caret == expected && selection.SelectionAnchor == anchor.Offset &&
                selection.SelectionCaret == expected.Offset && selection.CaretRectangle == field.GetTextInputState().CaretRectangle,
                "Shift-click extends from the exact bidi anchor to the clicked visual row.");

            Click(start, UiPointerButton.Secondary);
            Click(start, UiPointerButton.Middle);
            Check(field.SelectionAnchor == anchor && field.Caret == expected && keyboard.State == selection,
                "Secondary and middle buttons leave the editor selection intact.");

            Pointer(UiPointerKind.Touch, start, UiPointerPhase.Down, UiPointerButton.Primary);
            var touchAnchor = field.SelectionAnchor;
            Pointer(UiPointerKind.Mouse, end, UiPointerPhase.Move, UiPointerButton.None);
            Check(field.SelectionAnchor == touchAnchor && field.Caret == touchAnchor,
                "A mouse cannot move a captured touch selection with the same numeric pointer ID.");
            Pointer(UiPointerKind.Touch, end, UiPointerPhase.Move, UiPointerButton.None);
            Check(field.SelectionAnchor == touchAnchor && field.Caret == expected,
                "The original touch extends its selection to the shaped visual edge.");

            root.InputRouter.SetFocus(null);
            Pointer(UiPointerKind.Touch, start, UiPointerPhase.Move, UiPointerButton.None);
            Pointer(UiPointerKind.Touch, start, UiPointerPhase.Up, UiPointerButton.Primary);
            Check(field.SelectionAnchor == touchAnchor && field.Caret == expected,
                "An old captured pointer cannot edit the retained selection after focus is lost.");
        }

        void Click(UiPoint point, UiPointerButton button)
        {
            Pointer(UiPointerKind.Mouse, point, UiPointerPhase.Down, button);
            Pointer(UiPointerKind.Mouse, point, UiPointerPhase.Up, button);
        }

        void Pointer(UiPointerKind kind, UiPoint point, UiPointerPhase phase, UiPointerButton button) =>
            root.InputRouter.HandlePointer(new(kind, 0, point, point, button, phase, 0, true));
    }

    internal static void HoldDragOutsideEditorContinuesSelection()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(18);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        const string line = "A甲e\u0301";
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true,
            Padding = UiThickness.Zero, Text = string.Join('\n', Enumerable.Repeat(line, 8)) };
        var root = new UiRoot(field);
        int height = (int)MathF.Floor(font.LayoutHeight * 2);
        root.UpdateViewport(100, height);
        root.InputRouter.SetFocus(field);
        Pointer(UiPointerKind.Mouse, new(9, 6), UiPointerPhase.Down, UiPointerButton.Primary);
        var anchor = field.SelectionAnchor;
        var below = new UiPoint(9, height + 3 * font.LayoutHeight);
        Pointer(UiPointerKind.Mouse, below, UiPointerPhase.Move);
        int firstRow = field.CursorIndex / (line.Length + 1);
        Check(firstRow == 1, "Moving far outside the editor first selects up to the visible row.");
        field.UpdateTime(10);
        int nextRow = field.CursorIndex / (line.Length + 1);
        Check(nextRow == firstRow + 1 && field.SelectionAnchor == anchor &&
            keyboard.State.SelectionCaret == field.CursorIndex && keyboard.State.CaretRectangle.Y < height,
            "A stationary drag below the viewport extends to and reveals the next visual row.");
        field.UpdateTime(10.01);
        Check(field.CursorIndex / (line.Length + 1) == nextRow, "Selection scrolling is paced independently of the frame rate.");
        field.UpdateTime(10.5);
        Check(field.CursorIndex / (line.Length + 1) == nextRow + 1, "Holding the pointer still advances another row.");

        var above = new UiPoint(9, -.2f);
        Pointer(UiPointerKind.Mouse, above, UiPointerPhase.Move);
        int topRow = field.CursorIndex / (line.Length + 1);
        field.UpdateTime(11);
        Check(field.CursorIndex / (line.Length + 1) == topRow - 1 && field.SelectionAnchor == anchor,
            "Moving the held pointer above the editor reverses the scroll without replacing the anchor.");
        Pointer(UiPointerKind.Mouse, above, UiPointerPhase.Up, UiPointerButton.Primary);
        var released = field.Caret;
        field.UpdateTime(12);
        Check(field.Caret == released, "Releasing the pointer stops automatic selection scrolling.");

        field.Multiline = false;
        field.Text = "甲👩‍💻乙Z";
        font.ScaleX = 8;
        const int width = 26;
        root.UpdateViewport(width, 40);
        field.SetCursorIndex(0);
        Pointer(UiPointerKind.Touch, new(.1f, 8), UiPointerPhase.Down, UiPointerButton.Primary);
        var right = new UiPoint(width + .2f, 8);
        Pointer(UiPointerKind.Touch, right, UiPointerPhase.Move);
        Check(field.CursorIndex == 0, "The pointer initially reaches a wide glyph with its far edge still off-screen.");
        field.UpdateTime(20);
        Check(field.CursorIndex == 1 && field.SelectionStart == 0 && keyboard.State.CaretRectangle.X < width,
            "An off-screen wide glyph can still be selected and revealed while holding outside the single-line viewport.");
        field.UpdateTime(20.5);
        Check(field.CursorIndex == 1 + "👩‍💻".Length, $"Horizontal scrolling advances by a complete shaped grapheme, got {field.Caret}.");
        Pointer(UiPointerKind.Touch, new(width - 2, 8), UiPointerPhase.Move);
        var inside = field.Caret;
        field.UpdateTime(20.8);
        Check(field.Caret == inside, "Returning inside the text viewport stops automatic scrolling during the drag.");
        Pointer(UiPointerKind.Touch, right, UiPointerPhase.Move);
        Pointer(UiPointerKind.Touch, right, UiPointerPhase.Cancel);
        var cancelled = field.Caret;
        field.UpdateTime(21);
        Check(field.Caret == cancelled, "A cancelled touch also stops automatic selection scrolling.");

        root.AutoUpdateViewportFromScreen = false;
        field.SetCursorIndex(0);
        Pointer(UiPointerKind.Mouse, new(.1f, 8), UiPointerPhase.Down, UiPointerButton.Primary);
        Pointer(UiPointerKind.Mouse, right, UiPointerPhase.Move);
        root.Update();
        Check(field.CursorIndex == 1, "The UI root advances the held selection without a new input event.");
        Pointer(UiPointerKind.Mouse, right, UiPointerPhase.Up, UiPointerButton.Primary);
        root.InputRouter.SetFocus(null);

        void Pointer(UiPointerKind kind, UiPoint point, UiPointerPhase phase, UiPointerButton button = UiPointerButton.None) =>
            root.InputRouter.HandlePointer(new(kind, 0, point, point, button, phase, 0, true));
    }

    internal static void WrapMultilinePlaceholder()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(160, 100);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true, Padding = new(3),
            FillColor = Color.Black, BorderColor = Color.Black, TextColor = Color.White, PlaceholderColor = Color.White };
        var root = new UiRoot(field);
        var graphics = image.GetGraphics(app.Render);
        try
        {
            int[] Draw()
            {
                graphics.Clear(Color.Black);
                field.DrawTree(graphics);
                return driver.ReadArgb(image);
            }

            foreach (var (row, hint) in new[] { ("甲乙", "甲乙丙丁戊己"), ("甲乙丙", "甲乙丙丁戊己"), ("甲乙丙", "甲乙丙\nAאב") })
            {
                int innerWidth = (int)MathF.Ceiling(font.LayoutText(row).Width + 1);
                root.UpdateViewport(innerWidth + 6, image.Height);
                field.Placeholder = hint;
                field.Text = hint;
                var expected = Draw();
                var layout = font.LayoutText(hint, innerWidth, lineSpacing: font.LayoutHeight);
                Check(layout.Lines.Count >= 2 && expected.Skip((int)(3 + layout.Lines[1].Top) * image.Width).Any(p => p != expected[0]),
                    "The editable text has visible ink on another row.");
                field.Text = "";
                Check(Draw().SequenceEqual(expected), "The multiline placeholder paints the same wrapped rows as the same text.");
            }

            root.InputRouter.SetFocus(field);
            var emptyCaret = keyboard.State.CaretRectangle;
            root.MouseDown(10, (int)font.LayoutHeight + 8, 0, 1);
            root.MouseUp(10, (int)font.LayoutHeight + 8, 0, 1);
            Check(field.Text.Length == 0 && field.CursorIndex == 0 && keyboard.State.CaretRectangle == emptyCaret,
                "A click on the second placeholder row leaves the empty editor's caret on the first row.");
        }
        finally
        {
            root.InputRouter.SetFocus(null);
            graphics.PrepareForReuse();
        }
    }

    internal static void NavigateAfterReflow()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        try
        {
            foreach (var (resize, mask) in new[] { (false, '\0'), (true, '\0'), (false, '*') })
            {
                int width = 200, height = (int)MathF.Ceiling(font.LayoutHeight * 5);
                root.UpdateViewport(width, height);
                field.PasswordChar = mask;
                field.Text = "甲乙丙丁\n短\n甲乙丙丁戊己";
                field.SetCursorIndex(3);
                root.KeyDown(KeyCode.Down);
                Check(field.CursorIndex == 6, "The first Down retains the preferred column on a short row.");

                if (resize)
                {
                    width = (int)MathF.Ceiling(font.LayoutText("甲乙丙").Width + 1);
                    root.UpdateViewport(width, height);
                }
                else field.Text = mask == '\0' ? "甲乙丙\n短字\n甲乙丙丁戊己" : "甲乙丙丁\n新\n甲乙丙丁戊己";

                var layout = font.LayoutText(mask == '\0' ? field.Text : "****\n*\n******", width, lineSpacing: font.LayoutHeight);
                var position = layout.GetCaretPosition(field.Caret);
                int row = layout.GetLineIndex(field.Caret);
                var expected = layout.HitTestCaret(position.X, layout.Lines[row + 1].Top);
                var destination = layout.GetCaretPosition(expected);
                root.KeyDown(KeyCode.Down);
                var rect = keyboard.State.CaretRectangle;
                Check(field.Caret == expected && rect.X == (int)MathF.Floor(destination.X) && rect.Y == (int)MathF.Floor(destination.Y),
                    $"Down follows the current rendered column (resize={resize}, masked={mask != '\0'}): expected offset {expected.Offset}, got {field.CursorIndex}.");
            }
        }
        finally { root.InputRouter.SetFocus(null); }
    }

    internal static void NavigateAtVerticalLimits()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.UpdateViewport(200, 64);
        root.InputRouter.SetFocus(field);
        try
        {
            foreach (var (text, offset, key) in new[] { ("A\u200b\u2060B\nZ", 2, KeyCode.Up), ("Z\nA\u200b\u2060B", 4, KeyCode.Down) })
            {
                field.Text = text;
                var caret = new TextCaret(offset, TextAffinity.Upstream);
                field.SetSelection(caret, caret);
                var position = keyboard.State.CaretRectangle;
                root.KeyDown(key);
                Check(field.Caret == caret && field.SelectionAnchor == caret && keyboard.State.CaretRectangle == position,
                    $"{key} at a vertical limit preserves the exact source stop among coincident invisible carets.");

                var anchor = new TextCaret(offset - 1, TextAffinity.Upstream);
                field.SetSelection(anchor, caret);
                app.UI.Services.KeyDown[(int)KeyCode.Shift] = true;
                root.KeyDown(key);
                app.UI.Services.KeyDown[(int)KeyCode.Shift] = false;
                Check(field.Caret == caret && field.SelectionAnchor == anchor && keyboard.State.CaretRectangle == position,
                    $"Shift+{key} keeps both selection ends when no next row exists.");

                root.KeyDown(key);
                Check(field.Caret == caret && field.SelectionAnchor == caret && keyboard.State.CaretRectangle == position,
                    $"{key} collapses the selection to the unchanged active caret at the vertical limit.");
            }
        }
        finally { root.InputRouter.SetFocus(null); }
    }

    internal static void ReconcileNativeSelectionGeometry()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true, Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        try
        {
            const string text = "甲乙丙丁";
            int width = (int)MathF.Ceiling(font.LayoutText("甲乙").Width) + 1;
            root.UpdateViewport(width, 80);
            field.Text = text;
            var rowEnd = new TextCaret(2, TextAffinity.Upstream);
            field.SetSelection(rowEnd, rowEnd);
            var rowEndRect = keyboard.State.CaretRectangle;
            var echo = field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, text.Length, text, 2, 2));
            Check(field.Caret == rowEnd && field.SelectionAnchor == rowEnd && echo.CaretRectangle == rowEndRect,
                "A native replacement echo keeps the caret on the same side of a soft wrap.");

            foreach (var edit in new[] { TextInputEdit.SetSelection(0, 2), TextInputEdit.ReplaceRange(0, text.Length, text, 0, 2) })
            {
                field.SetSelection(rowEnd, rowEnd);
                var updated = field.ApplyTextInputEdit(edit);
                Check(field.Caret == rowEnd && updated.SelectionAnchor == 0 && updated.SelectionCaret == 2 &&
                    keyboard.State.CaretRectangle == rowEndRect,
                    "A native change to the anchor preserves the unmoved caret's visual position.");
            }
            Check(!field.Undo(), "A native selection update must not record a text edit.");

            root.UpdateViewport(200, 80);
            const string rows = "甲乙丙丁\n短\n甲乙丙丁";
            field.Text = rows;
            foreach (var (nativeCaret, expected) in new[] { (6, 10), (5, 7) })
            {
                field.SetCursorIndex(3);
                root.KeyDown(KeyCode.Down);
                Check(field.CursorIndex == 6, "Vertical movement clamps to the end of the short row.");
                field.ApplyTextInputEdit(TextInputEdit.ReplaceRange(0, rows.Length, rows, nativeCaret, nativeCaret));
                root.KeyDown(KeyCode.Down);
                Check(field.CursorIndex == expected && keyboard.State.SelectionCaret == expected,
                    $"The next row must use the correct preferred column after a native selection of {nativeCaret}.");
            }
        }
        finally { root.InputRouter.SetFocus(null); }
    }

    internal static void NavigateLineEdges()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Text = "Aאב👩‍💻Z", Padding = UiThickness.Zero };
        var root = new UiRoot(field);
        root.UpdateViewport(200, 64);
        root.InputRouter.SetFocus(field);
        try
        {
            var layout = font.LayoutText(field.Text);
            var leftOfHebrew = new TextCaret(1, TextAffinity.Upstream);
            var afterHebrew = new TextCaret(3);
            Check(layout.GetCaretPosition(leftOfHebrew).X != layout.GetCaretPosition(new(1)).X,
                "The selection anchor has two different visual positions at the bidi boundary.");
            foreach (bool multiline in new[] { false, true })
            {
                field.Multiline = multiline;
                foreach (var (key, edge) in new[] { (KeyCode.Home, new TextCaret(0)),
                    (KeyCode.End, new TextCaret(field.Text.Length, TextAffinity.Upstream)) })
                {
                    foreach (var (start, end) in new[] { (leftOfHebrew, afterHebrew), (afterHebrew, leftOfHebrew) })
                    {
                        field.SetSelection(start, end);
                        root.KeyDown(key);
                        Check(field.Caret == edge && field.SelectionAnchor == edge &&
                            keyboard.State.CaretRectangle.X == (int)MathF.Floor(layout.GetCaretPosition(edge).X),
                            $"{key} goes to the laid-out line edge from either selection direction (multiline={multiline}).");
                    }

                    field.SetSelection(leftOfHebrew, afterHebrew);
                    app.UI.Services.KeyDown[(int)KeyCode.Shift] = true;
                    root.KeyDown(key);
                    app.UI.Services.KeyDown[(int)KeyCode.Shift] = false;
                    Check(field.SelectionAnchor == leftOfHebrew && field.Caret == edge &&
                        keyboard.State.SelectionAnchor == leftOfHebrew.Offset && keyboard.State.SelectionCaret == edge.Offset,
                        $"Shift+{key} preserves the anchor's side of the bidi boundary (multiline={multiline}).");
                }
            }
        }
        finally { root.InputRouter.SetFocus(null); }
    }

    internal static void NavigateMaskedText()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        const string emoji = "👩‍💻", firstRow = emoji + "e\u0301";
        var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = true,
            Text = firstRow + "甲", PasswordChar = '*', Padding = UiThickness.Zero };
        field.Arrange(new(0, 0, font.LayoutText("**").Width + 1, 64));
        var root = new UiRoot(field);
        root.InputRouter.SetFocus(field);
        try
        {
            var rowEnd = new TextCaret(firstRow.Length, TextAffinity.Upstream);
            var nextRow = new TextCaret(firstRow.Length);
            field.SetSelection(nextRow, nextRow);
            var nextRowRect = keyboard.State.CaretRectangle;
            field.SetSelection(rowEnd, rowEnd);
            var rowEndRect = keyboard.State.CaretRectangle;
            Check(rowEndRect.Y < nextRowRect.Y, "The masked layout wraps between complete source graphemes.");

            root.KeyDown(KeyCode.Right);
            Check(field.Caret == nextRow && keyboard.State.CaretRectangle == nextRowRect,
                "Right follows the masked soft wrap without changing the source offset.");
            root.KeyDown(KeyCode.Left);
            Check(field.Caret == rowEnd && keyboard.State.CaretRectangle == rowEndRect,
                "Left returns to the other visible caret at the same source offset.");

            field.Multiline = false;
            font.ParagraphDirection = TextParagraphDirection.RightToLeft;
            field.Arrange(new(0, 0, 180, 64));
            field.SetCursorIndex(0);
            var startRect = keyboard.State.CaretRectangle;
            root.KeyDown(KeyCode.Left);
            Check(field.CursorIndex == emoji.Length && keyboard.State.CaretRectangle.X < startRect.X,
                "Left moves through the whole source emoji to the next edge of the RTL mask.");
            root.KeyDown(KeyCode.Right);
            Check(field.CursorIndex == 0 && keyboard.State.CaretRectangle == startRect,
                "Right restores the visually adjacent edge of the RTL mask.");

            field.SetSelection(0, firstRow.Length);
            var leftRect = keyboard.State.CaretRectangle;
            root.KeyDown(KeyCode.Left);
            Check(field.CursorIndex == firstRow.Length && field.SelectionStart == firstRow.Length &&
                keyboard.State.CaretRectangle == leftRect, "Left collapses the selection to its visually left edge.");

            field.PasswordChar = '\u0301';
            field.SetCursorIndex(0);
            root.KeyDown(KeyCode.Right);
            Check(field.CursorIndex == emoji.Length, "A joining mask character keeps each source grapheme editable.");
        }
        finally { root.InputRouter.SetFocus(null); }
    }

    internal static void NavigateDuringComposition()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        foreach (bool multiline in new[] { false, true })
        {
            var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = multiline,
                Text = "ABCDXY", Padding = UiThickness.Zero };
            field.Arrange(new(0, 0, 180, 64));
            var root = new UiRoot(field);
            root.InputRouter.SetFocus(field);
            try
            {
                foreach (char mask in new[] { '\0', '*' })
                {
                    field.PasswordChar = mask;
                    foreach (var key in new[] { KeyCode.Left, KeyCode.Right, KeyCode.Home, KeyCode.End })
                    {
                        field.Text = "ABCDXY";
                        field.SetSelection(1, 4);
                        field.ApplyTextComposition(new("甲", 1, 0));
                        var preview = keyboard.State.CaretRectangle;
                        root.KeyDown(key);
                        root.KeyUp(key);
                        Check(field.IsComposing && field.SelectionStart == 1 && field.CursorIndex == 4 &&
                            keyboard.State.CaretRectangle == preview,
                            $"{key} must leave the native preedit and its replacement range intact (multiline={multiline}, masked={mask != '\0'}).");
                        field.CommitTextInput("甲");
                        Check(field.Text == "A甲XY" && field.CursorIndex == 2,
                            "The IME result still replaces the original committed range.");
                    }
                }
            }
            finally { root.InputRouter.SetFocus(null); }
        }
    }

    internal static void HitTestCompositionPreview()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        const string committed = "前甲乙丙丁後尾";
        foreach (bool multiline in new[] { false, true })
        {
            var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = multiline,
                Padding = UiThickness.Zero };
            var root = new UiRoot(field);
            root.InputRouter.SetFocus(field);
            try
            {
                foreach (char mask in new[] { '\0', '*' })
                {
                    field.PasswordChar = mask;
                    string preview = mask == '\0' ? "前拼後尾" : "****";
                    int width = multiline ? (int)MathF.Ceiling(font.LayoutText(preview[..2]).Width + 1) : 180;
                    root.UpdateViewport(width, (int)MathF.Ceiling(font.LayoutHeight * 4));
                    var layout = font.LayoutText(preview, width);
                    var afterSuffix = layout.GetCaretPosition(new(3, TextAffinity.Upstream));
                    int x = (int)MathF.Ceiling(afterSuffix.X) - 1, y = (int)MathF.Ceiling(afterSuffix.Y) + 1;
                    Check(layout.HitTestCaret(x, y).Offset == 3 && (!multiline || y >= font.LayoutHeight),
                        "The click is on the visible suffix of the preedit, including on a wrapped row.");

                    foreach (bool drag in new[] { false, true })
                    {
                        field.Text = committed;
                        if (drag) root.MouseDown(1, 1, 0, 1);
                        field.SetSelection(1, 5);
                        field.ApplyTextComposition(new("拼", 1, 0));
                        if (drag) root.MouseMove(x, y);
                        else root.MouseDown(x, y, 0, 1);
                        root.MouseUp(x, y, 0, 1);
                        int expectedAnchor = drag ? 1 : 6;
                        Check(!field.IsComposing && field.Text == committed && field.CursorIndex == 6 &&
                            keyboard.State.SelectionAnchor == expectedAnchor && keyboard.State.SelectionCaret == 6,
                            $"The visible suffix maps back to the committed offset (multiline={multiline}, masked={mask != '\0'}, drag={drag}): got {field.CursorIndex}.");
                    }
                }
            }
            finally { root.InputRouter.SetFocus(null); }
        }
    }

    internal static void CancelCompositionAtCaret()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(20);
        using var image = driver.CreateRenderTarget(128, 64);
        var keyboard = new TestKeyboard();
        app.UI.Services.TextInput = keyboard;
        var graphics = image.GetGraphics(app.Render);
        try
        {
            foreach (bool multiline in new[] { false, true })
            foreach (int markedCaret in new[] { 0, 2 })
            {
                var field = new UiTextInputNode { RootServices = app.UI.Services, Font = font, Multiline = multiline,
                    Text = "A", Padding = UiThickness.Zero };
                field.Arrange(new(0, 0, image.Width, image.Height));
                var root = new UiRoot(field);
                root.InputRouter.SetFocus(field);
                var committedCaret = keyboard.State.CaretRectangle;
                int[] Draw()
                {
                    graphics.Clear(Color.Black);
                    field.DrawTree(graphics);
                    return driver.ReadArgb(image);
                }
                var committedPixels = Draw();
                field.ApplyTextComposition(new("甲乙", markedCaret, 0));
                Check(keyboard.State.IsComposing && !Draw().SequenceEqual(committedPixels),
                    "The native state reports preedit even when it keeps the committed caret position.");
                Check(markedCaret == 0 ? keyboard.State.CaretRectangle == committedCaret : keyboard.State.CaretRectangle.X > committedCaret.X,
                    "The native caret follows the position within the preedit.");

                UiPoint point = new(.25f, 6);
                field.OnPointerEvent(root.InputRouter, new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
                Check(field.Caret == new TextCaret(0) && field.Text == "A" && !field.IsComposing,
                    "Clicking the existing insertion point cancels preedit and preserves the source text.");
                Check(!keyboard.State.IsComposing && keyboard.State.CaretRectangle == committedCaret,
                    $"Cancelling preedit must restore the native caret even when the selection stays put (multiline={multiline}).");
                Check(Draw().SequenceEqual(committedPixels), "The editor draws the committed text again after cancellation.");
                root.InputRouter.SetFocus(null);
            }
        }
        finally { graphics.PrepareForReuse(); }
    }

    private static void CheckMarkedRangePainting(IGraphicsDriver driver, TestApp app, UiTextInputNode field, Font font)
    {
        using var image = driver.CreateRenderTarget(80, 150);
        var g = image.GetGraphics(app.Render);
        var previous = field.CursorColor;
        try
        {
            field.CursorColor = new(255, 0, 255);
            field.Arrange(new(0, 0, font.StringWidth("甲") + 1, 140));
            field.Text = "甲\n\n乙";
            field.SetCursorIndex(2);
            g.Clear(Color.Black);
            field.DrawTree(g);
            int blankPixel = ((int)font.LayoutHeight + 3) * image.Width + 3;
            int blank = driver.ReadArgb(image)[blankPixel];
            field.SetSelection(2, 3);
            g.Clear(Color.Black);
            field.DrawTree(g);
            Check(driver.ReadArgb(image)[blankPixel] != blank, "Selecting the newline of an empty editor row must highlight it.");
            field.Text = "";
            int[] Paint(int selected)
            {
                field.ApplyTextComposition(new("甲乙丙", 0, selected));
                g.Clear(Color.Black);
                field.DrawTree(g);
                return driver.ReadArgb(image);
            }
            var plain = Paint(0);
            var marked = Paint(2);
            for (int row = 0; row < 3; row++)
            {
                int pixel = ((row + 1) * (int)font.LayoutHeight - 3) * image.Width + 5;
                Check((marked[pixel] != plain[pixel]) == (row < 2),
                    "The preedit selection underline follows only the selected parts of the wrapped rows.");
            }
        }
        finally
        {
            field.ApplyTextComposition(new("", 0, 0));
            field.CursorColor = previous;
            g.PrepareForReuse();
        }
    }
}
