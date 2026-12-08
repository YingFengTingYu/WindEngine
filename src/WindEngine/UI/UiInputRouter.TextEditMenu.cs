namespace WindEngine.UI;

public sealed partial class UiInputRouter
{
    private TextEditPopup textEditPopup;

    internal void ShowTouchSelectionMenu(UiTextInputNode editor)
    {
        if (FocusedNode != editor || editor.ContextMenu != null || !editor.HasEditSelection) return;
        // No point hit-test: a completed drag already owns the exact range.
        ShowTextEditMenu(editor, null, touch: true);
    }

    private bool ShowTextEditMenu(UiTextInputNode editor, UiPoint? point, bool touch)
    {
        CloseTextEditMenu();
        if (editor.IsComposing || !CanFocus(editor) || editor.Font == null) return false;
        if (FocusedNode != editor) SetFocus(editor, false);
        if (!editor.PrepareEditMenu(point, touch)) return false;
        textEditPopup = RootNode.Add(new TextEditPopup(editor, touch, point, () => CloseTextEditMenu()));
        textEditPopup.UpdatePlacement(this);
        return true;
    }

    private bool CloseTextEditMenu()
    {
        if (textEditPopup == null) return false;
        var old = textEditPopup;
        textEditPopup = null;
        RootNode.RemoveChild(old);
        return true;
    }

    private void UpdateTextEditMenu()
    {
        if (textEditPopup == null) return;
        if (FocusedNode != textEditPopup.Editor || !IsInputReachable(textEditPopup.Editor) ||
            textEditPopup.Editor.IsComposing || !RootNode.ContainsNode(textEditPopup))
        {
            CloseTextEditMenu();
            return;
        }
        textEditPopup.UpdatePlacement(this);
    }

    private sealed class TextEditPopup : UiPanelNode
    {
        private static readonly UiTextInputNode.EditCommand[] Commands =
        [
            UiTextInputNode.EditCommand.SelectAll, UiTextInputNode.EditCommand.Cut,
            UiTextInputNode.EditCommand.Copy, UiTextInputNode.EditCommand.Paste,
        ];
        private readonly UiPanelNode bar;
        private readonly EditButton[] buttons = new EditButton[Commands.Length];
        private readonly float[] buttonWidths = new float[Commands.Length];
        private readonly int[] buttonRows = new int[Commands.Length];
        private readonly float[] rowWidths = new float[Commands.Length];
        private readonly int[] rowCounts = new int[Commands.Length];
        private Localization localization;
        private int localizedRevision = int.MinValue;
        private readonly Handle first, last;
        private readonly UiPoint? at;
        private readonly bool touch;
        private int commandIndex = -1;

        internal UiTextInputNode Editor { get; }

        internal TextEditPopup(UiTextInputNode editor, bool touch, UiPoint? at, Action close)
        {
            Editor = editor;
            this.touch = touch;
            this.at = at;
            Layout = UiLayoutSpec.Fill();
            ZIndex = int.MaxValue;
            HitTestMode = UiHitTestMode.ChildrenOnly;
            first = Add(new Handle(editor, true) { HitTestMode = UiHitTestMode.Self });
            last = Add(new Handle(editor, false) { HitTestMode = UiHitTestMode.Self });
            bar = Add(new UiPanelNode { FillColor = new(32, 38, 48), HitTestMode = UiHitTestMode.Opaque });
            for (int i = 0; i < buttons.Length; i++)
            {
                var command = Commands[i];
                var row = buttons[i] = bar.Add(new EditButton
                {
                    Font = editor.Font, Focusable = false,
                    NormalColor = new(32, 38, 48), HoverColor = new(57, 70, 92),
                    PressedColor = new(72, 88, 114),
                });
                row.Activated = _ =>
                {
                    if (!editor.ExecuteEditCommand(command)) return;
                    if (command != UiTextInputNode.EditCommand.SelectAll) close();
                };
            }
        }

        internal bool HandleCommand(UiInputRouter router, UiCommand command)
        {
            // Keyboard and controller context commands do not move focus away
            // from the native editor; navigate the menu independently.
            if (at.HasValue || touch) return false;
            if (command == UiCommand.Activate)
            {
                if (commandIndex >= 0 && buttons[commandIndex].Enabled)
                    buttons[commandIndex].PressAndActivate(router);
                return true;
            }
            int direction = command switch
            {
                UiCommand.MoveUp or UiCommand.MovePrevious => -1,
                UiCommand.MoveDown or UiCommand.MoveNext => 1,
                _ => 0,
            };
            if (direction == 0) return false;
            for (int i = 1; i <= buttons.Length; i++)
            {
                int start = commandIndex < 0 ? (direction > 0 ? -1 : 0) : commandIndex;
                int next = (start + i * direction + buttons.Length) % buttons.Length;
                if (!buttons[next].Enabled) continue;
                commandIndex = next;
                break;
            }
            UpdateCommandHighlight();
            return true;
        }

        private void UpdateCommandHighlight()
        {
            if (at.HasValue || touch) return;
            if (commandIndex < 0 || !buttons[commandIndex].Enabled)
                commandIndex = Array.FindIndex(buttons, row => row.Enabled);
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].NormalColor = i == commandIndex ? new(57, 70, 92) : new(32, 38, 48);
        }

        private sealed class EditButton : UiMenuButtonNode
        {
            protected override void DrawSelf(Graphics g)
            {
                Graphics clipped = Graphics.GetNew(g);
                clipped.ClipRect(GetAbsoluteBounds().ToFRect());
                base.DrawSelf(clipped);
                clipped.PrepareForReuse();
            }
        }

        private void UpdateLabels()
        {
            Localization current = Editor.Services?.Localization;
            int revision = current?.Revision ?? 0;
            if (current == localization && revision == localizedRevision) return;
            localization = current;
            localizedRevision = revision;
            var candidates = current?.GetEngineTextCandidates(Editor.Services?.GetMenuSystemLanguage) ?? [];
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                buttons[i].Text = current?.ResolveEngineText(EditorMenuTranslations.Keys[i], candidates,
                    locale => EditorMenuTranslations.Lookup(locale, index)) ?? EditorMenuTranslations.English(i);
            }
        }

        private (float Width, int Rows) MeasureButtons(float available)
        {
            float total = 0, widest = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                buttons[i].Font = Editor.Font;
                buttonWidths[i] = Math.Min(available, MathF.Max(touch ? 48 : 100, buttons[i].MeasureTextWidth() + 20));
                total += buttonWidths[i];
                widest = Math.Max(widest, buttonWidths[i]);
            }
            float width = Math.Min(available, touch ? MathF.Max(308, total) : MathF.Max(132, widest));
            if (!touch) return (width, buttons.Length);

            Array.Clear(rowWidths);
            Array.Clear(rowCounts);
            int row = 0;
            for (int i = 0; i < buttons.Length; i++)
            {
                float item = buttonWidths[i];
                if (rowCounts[row] != 0 && rowWidths[row] + item > width + .001f) row++;
                buttonRows[i] = row;
                rowWidths[row] += item;
                rowCounts[row]++;
            }
            return (width, row + 1);
        }

        internal void UpdatePlacement(UiInputRouter router)
        {
            UpdateLabels();
            var root = router.RootNode;
            var viewport = root.Services?.ConstrainToSafeArea(root.GetAbsoluteBounds()) ?? root.GetAbsoluteBounds();
            var keyboard = root.Services?.TextInput;
            int occlusion = keyboard is ITextInputOcclusion overlay ? overlay.TextInputOcclusionHeight : keyboard?.VirtualKeyboardHeight ?? 0;
            if (occlusion > 0 && root.Services?.ScreenScales is { } scales)
            {
                float keyboardTop = scales.InvMapTouchY(Math.Max(0, scales.Height - occlusion)) -
                    root.RootOrigin.Y - root.RootKeyboardOffsetY;
                viewport = new(viewport.X, viewport.Y, viewport.Width, Math.Max(0, Math.Min(viewport.Bottom, keyboardTop) - viewport.Y));
            }

            var head = Editor.GetEditCaretBounds(true);
            var tail = Editor.GetEditCaretBounds(false);
            bool handlesVisible = touch && (Editor.HasEditSelection || first.Dragging || last.Dragging);
            float spread = head.Height > 0 && tail.Height > 0 && Math.Abs(head.Bottom - tail.Bottom) < 2
                ? Math.Max(0, 28 - Math.Abs(head.X - tail.X)) * .5f : 0;
            if (head.X > tail.X) spread = -spread;
            PlaceHandle(first, head, -spread, handlesVisible, viewport);
            PlaceHandle(last, tail, spread, handlesVisible, viewport);
            bar.Visible = !first.Dragging && !last.Dragging && viewport.Width > 0 && viewport.Height > 0;
            if (bar.Visible)
            {
                var focus = tail.Height > 0 ? tail : Editor.GetAbsoluteBounds();
                var (width, rows) = MeasureButtons(viewport.Width);
                float height = Math.Min(viewport.Height, rows * MathF.Max(touch ? 44 : 34, Editor.Font.LayoutHeight + 14));
                float x = touch ? (head.Height > 0 && Math.Abs(focus.Top - head.Top) < 1
                    ? (head.X + focus.X) / 2 : focus.X) - width / 2 : at?.X ?? focus.X;
                float up = (touch ? focus.Top - 8 : at?.Y ?? focus.Top) - height;
                float down = touch ? focus.Bottom + (handlesVisible ? 24 : 8) : at?.Y ?? focus.Bottom;
                float y = touch ? (up >= viewport.Top ? up : down) :
                    (down + height <= viewport.Bottom ? down : up);
                var newBounds = new UiRect(Math.Clamp(x, viewport.Left, viewport.Right - width),
                    Math.Clamp(y, viewport.Top, viewport.Bottom - height), width, height);
                SetScreenBounds(bar, newBounds);
                float h = height / rows;
                float left = 0;
                int previousRow = -1;
                for (int i = 0; i < buttons.Length; i++)
                {
                    var button = buttons[i];
                    button.Enabled = Editor.CanEdit(Commands[i]);
                    int row = touch ? buttonRows[i] : i;
                    if (row != previousRow) { left = 0; previousRow = row; }
                    float w = touch ? buttonWidths[i] + (width - rowWidths[row]) / rowCounts[row] : width;
                    SetBounds(button, new(left, row * h, w, h));
                    left += w;
                }
                UpdateCommandHighlight();
            }

            var bounds = new UiRect(0, 0, root.Bounds.Width, root.Bounds.Height);
            if (Bounds != bounds || IsArrangeDirty || IsMeasureDirty)
            {
                Measure(new(bounds.Width, bounds.Height));
                Arrange(bounds);
            }
        }

        private void PlaceHandle(Handle handle, UiRect caretBounds, float spread, bool show, UiRect viewport)
        {
            const float width = 28, height = 26;
            handle.Visible = show && (handle.Dragging || caretBounds.Height > 0 && viewport.Width >= width && viewport.Height >= height);
            if (!handle.Visible || caretBounds.Height <= 0 || viewport.Width < width || viewport.Height < height) return;
            SetScreenBounds(handle, new(Math.Clamp(caretBounds.X - width / 2 + spread, viewport.Left, viewport.Right - width),
                Math.Clamp(caretBounds.Bottom - 2, viewport.Top, viewport.Bottom - height), width, height));
            handle.CaretX = caretBounds.X;
        }

        private void SetScreenBounds(UiNode node, UiRect bounds)
        {
            var p = AbsoluteToLocal(new UiPoint(bounds.X, bounds.Y));
            SetBounds(node, new(p.X, p.Y, bounds.Width, bounds.Height));
        }

        private static void SetBounds(UiNode node, UiRect rect)
        {
            if (node.Layout.Offset == new UiPoint(rect.X, rect.Y) && node.Layout.Width == rect.Width && node.Layout.Height == rect.Height) return;
            node.Layout = UiLayoutSpec.Absolute(rect.X, rect.Y, rect.Width, rect.Height);
        }

        private sealed class Handle(UiTextInputNode editor, bool first) : UiNode
        {
            private (UiPointerKind Kind, int Id)? pointer;
            private UiPoint grab;
            internal bool Dragging => pointer != null;
            internal float CaretX { get; set; }

            protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e)
            {
                var key = (e.Kind, e.PointerId);
                switch (e.Phase)
                {
                    case UiPointerPhase.Down when e.Button == UiPointerButton.Primary && pointer == null:
                        var caret = editor.GetEditCaretBounds(first);
                        grab = new(caret.X - e.Position.X, caret.Top + caret.Height / 2 - e.Position.Y);
                        pointer = key;
                        return true;
                    case UiPointerPhase.Move when pointer == key:
                        editor.DragEditHandle(first, new(e.Position.X + grab.X, e.Position.Y + grab.Y));
                        return true;
                    case UiPointerPhase.Cancel or UiPointerPhase.Up when pointer == key:
                        pointer = null;
                        return true;
                    default:
                        return false;
                }
            }

            protected override void DrawSelf(Graphics g)
            {
                var b = GetAbsoluteBounds();
                float x = Math.Clamp(CaretX, b.Left + 5, b.Right - 5);
                var color = new Color(117, 188, 255);
                UiImageDrawing.FillRectMatrix(g, new(x - 1, b.Top, 2, 10), color);
                UiImageDrawing.FillRectMatrix(g, new(x - 5, b.Top + 8, 10, 10), color);
            }
        }
    }
}
