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
        private static readonly (UiTextInputNode.EditCommand Command, string Label)[] Commands =
        [
            (UiTextInputNode.EditCommand.SelectAll, "Select all"),
            (UiTextInputNode.EditCommand.Cut, "Cut"),
            (UiTextInputNode.EditCommand.Copy, "Copy"),
            (UiTextInputNode.EditCommand.Paste, "Paste"),
        ];
        private readonly UiPanelNode bar;
        private readonly UiMenuButtonNode[] buttons = new UiMenuButtonNode[Commands.Length];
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
                var (command, label) = Commands[i];
                var row = buttons[i] = bar.Add(new UiMenuButtonNode
                {
                    Text = label, Font = editor.Font, Focusable = false,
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

        internal void UpdatePlacement(UiInputRouter router)
        {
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
                float width = Math.Min(viewport.Width, touch ? Math.Max(308, Editor.Font.Height * 14) : Math.Max(132, Editor.Font.Height * 7));
                float height = Math.Min(viewport.Height, touch ? 44 : 136);
                float x = touch ? (head.Height > 0 && Math.Abs(focus.Top - head.Top) < 1
                    ? (head.X + focus.X) / 2 : focus.X) - width / 2 : at?.X ?? focus.X;
                float up = (touch ? focus.Top - 8 : at?.Y ?? focus.Top) - height;
                float down = touch ? focus.Bottom + (handlesVisible ? 24 : 8) : at?.Y ?? focus.Bottom;
                float y = touch ? (up >= viewport.Top ? up : down) :
                    (down + height <= viewport.Bottom ? down : up);
                var newBounds = new UiRect(Math.Clamp(x, viewport.Left, viewport.Right - width),
                    Math.Clamp(y, viewport.Top, viewport.Bottom - height), width, height);
                SetScreenBounds(bar, newBounds);
                for (int i = 0; i < buttons.Length; i++)
                {
                    var row = buttons[i];
                    row.Enabled = Editor.CanEdit(Commands[i].Command);
                    float w = touch ? width / buttons.Length : width;
                    float h = touch ? height : height / buttons.Length;
                    SetBounds(row, new(touch ? i * w : 0, touch ? 0 : i * h, w, h));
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
