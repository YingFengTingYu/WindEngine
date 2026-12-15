using WindEngine.Input;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.TextEditing;

namespace WindEngine.UI.Controls;

public partial class UiTextInputNode
{
    private const double SelectionScrollInterval = .06;
    private (UiPointerKind Kind, int Id)? draggingPointer;
    private (string Text, TextCaret Start, TextCaret End)? draggedWord;
    private UiPoint? dragPosition;
    private bool pressingClear;
    private (TextSnapshot Original, TextCaret Hit, UiPoint Origin)? movingSelection;
    private TextCaret? dropCaret;
    private double nextSelectionScroll;
    private bool IsWordDrag => draggedWord is { } word && ReferenceEquals(word.Text, Text);

    protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
    {
        var pointer = (e.Kind, e.PointerId);
        switch (e.Phase)
        {
            case UiPointerPhase.Wheel when Multiline:
                bool scrolled = PrepareLayout().Scroll(e.WheelSteps);
                if (scrolled)
                {
                    InvalidateVisual();
                    SyncNativeTextInputState();
                }
                return scrolled;
            case UiPointerPhase.Down when e.Button != UiPointerButton.Primary:
                if (draggingPointer == pointer) EndPointerSelection();
                return base.OnPointerEvent(inputRouter, e);
            case UiPointerPhase.Down:
                EndPointerSelection();
                draggingPointer = pointer;
                UiPoint downPoint = AbsoluteToLocal(e.Position);
                if (ShowClear && ClearBounds.Contains(downPoint))
                {
                    pressingClear = true;
                    return true;
                }
                var pointerCaret = GetPointerCaret(downPoint, preferContainingCell: e.ClickCount == 2);
                bool clearedComposition = ClearComposition(true);
                if (DragSelectionEnabled && e.Kind == UiPointerKind.Mouse && !e.GainedFocus && !IsReadOnly &&
                    !editor.Secure && !clearedComposition && !IsShiftDown() && e.ClickCount < 2 && HasSelection &&
                    pointerCaret.Offset >= editor.Selection.Start && pointerCaret.Offset <= editor.Selection.End)
                {
                    movingSelection = (editor.Snapshot, pointerCaret, downPoint);
                    return true;
                }
                if (e.ClickCount >= 3 || e.GainedFocus && SelectAllOnFocus)
                {
                    SetSelection(0, Text.Length);
                }
                else if (e.ClickCount == 2)
                {
                    BeginWordSelection(pointerCaret);
                }
                else
                {
                    SetSelection(IsShiftDown() ? SelectionAnchor : pointerCaret, pointerCaret);
                }

                ITextInputHandler inputHandler = ActiveTextInput;
                if (IsFocused && inputHandler is { Enabled: false })
                {
                    Session.Reopen(this);
                }
                else
                {
                    if (clearedComposition) SyncNativeTextInputState();
                    if (IsFocused && inputHandler is ISoftwareKeyboardHandler { RequestOnTouchRelease: false } keyboard)
                    {
                        keyboard.RequestSoftwareKeyboard(e.Kind == UiPointerKind.Touch);
                    }
                }

                return true;
            case UiPointerPhase.Move when draggingPointer == pointer:
                if (pressingClear) return true;
                if (movingSelection is { } move)
                {
                    var local = AbsoluteToLocal(e.Position);
                    if (Math.Abs(local.X - move.Origin.X) + Math.Abs(local.Y - move.Origin.Y) >= 3)
                    {
                        dropCaret = GetPointerCaret(ClampDragHit(local));
                        InvalidateVisual();
                    }
                    return true;
                }
                dragPosition = e.Position;
                UiPoint movePoint = ClampDragHit(AbsoluteToLocal(e.Position));
                var dragCaret = GetPointerCaret(movePoint, preferContainingCell: IsWordDrag);
                bool cancelledPreedit = ClearComposition(true);
                ExtendPointerSelection(dragCaret);
                if (cancelledPreedit) SyncNativeTextInputState();
                return true;
            case UiPointerPhase.Up when draggingPointer == pointer:
                if (pressingClear)
                {
                    EndPointerSelection();
                    if (ShowClear && ClearBounds.Contains(AbsoluteToLocal(e.Position))) Clear();
                    return true;
                }
                if (movingSelection is { } drag)
                {
                    var target = dropCaret;
                    EndPointerSelection();
                    if (drag.Original.Matches(editor) && !IsReadOnly && !editor.Secure && !IsComposing)
                    {
                        if (target.HasValue) ApplyChange(editor.DropSelection(target.Value.Offset, IsControlDown()));
                        else SetSelection(drag.Hit, drag.Hit);
                    }
                    return true;
                }
                bool showTouchMenu = e.Kind == UiPointerKind.Touch && dragPosition.HasValue && HasSelection;
                EndPointerSelection();
                if (showTouchMenu) inputRouter.ShowTouchSelectionMenu(this);
                else if (e.Kind == UiPointerKind.Touch && IsFocused && ContainsPoint(e.Position) &&
                    ActiveTextInput is ISoftwareKeyboardHandler { RequestOnTouchRelease: true } releaseKeyboard)
                {
                    releaseKeyboard.RequestSoftwareKeyboard(e.Kind == UiPointerKind.Touch);
                }
                return true;
            case UiPointerPhase.Cancel when draggingPointer == pointer:
                EndPointerSelection();
                return true;
            default:
                return base.OnPointerEvent(inputRouter, e);
        }
    }

    private TextCaret GetPointerCaret(UiPoint point, bool preferContainingCell = false)
    {
        var selection = IsFocused && HasSelection && !IsComposing ? editor.Selection : (TextSelection?)null;
        var hit = PrepareLayout().HitTest(point, preferContainingCell, selection);
        return editor.Composition.ToCommitted(hit);
    }

    private TextSelection WordAt(TextCaret hit) => editor.WordAt(hit, DictionaryBreaks);

    private void EndPointerSelection()
    {
        if (dropCaret.HasValue) InvalidateVisual();
        pressingClear = false;
        movingSelection = null;
        dropCaret = null;
        draggingPointer = null;
        draggedWord = null;
        dragPosition = null;
        nextSelectionScroll = 0;
    }

    protected override void OnHiddenFromTree()
    {
        EndPointerSelection();
        base.OnHiddenFromTree();
    }

    internal override void UpdateTime(double now)
    {
        base.UpdateTime(now);
        UpdateBlink(now);
        if (!IsFocused || IsComposing || Font == null || dragPosition is not { } position) return;
        var inner = InnerRect;
        if (inner.Width <= 0 || inner.Height <= 0) return;
        var local = AbsoluteToLocal(position);
        int vertical = Multiline ? Outside(local.Y, inner.Top, inner.Bottom) : 0;
        int horizontal = Outside(local.X, inner.Left, inner.Right);
        if (vertical == 0 && horizontal == 0)
        {
            nextSelectionScroll = 0;
            return;
        }
        if (now < nextSelectionScroll) return;
        nextSelectionScroll = now + SelectionScrollInterval;
        var next = vertical != 0 ? DragToAdjacentRow(inner, local.X, vertical) : DragPastHorizontalEdge(inner, local, horizontal);
        ExtendPointerSelection(next);
    }

    private void BeginWordSelection(TextCaret hit)
    {
        var (start, end) = WordAt(hit);
        draggedWord = (Text, start, end);
        SetSelection(start, end);
    }

    private void ExtendPointerSelection(TextCaret hit)
    {
        if (draggedWord is not { } word || !ReferenceEquals(word.Text, Text))
        {
            SetSelection(SelectionAnchor, hit);
            return;
        }

        var (start, end) = WordAt(hit);
        if (start.Offset < word.Start.Offset) SetSelection(word.End, start);
        else if (end.Offset > word.End.Offset) SetSelection(word.Start, end);
        else SetSelection(word.Start, word.End);
    }

    private static int Outside(float position, float start, float end) => position < start ? -1 : position >= end ? 1 : 0;

    private static float Inside(float position, float start, float end) =>
        Math.Clamp(position, start, Math.Max(start, BclCompat.BitDecrement(end)));

    private UiPoint ClampDragHit(UiPoint point)
    {
        var inner = InnerRect;
        return new(Inside(point.X, inner.Left, inner.Right), Inside(point.Y, inner.Top, inner.Bottom));
    }

    private TextCaret DragToAdjacentRow(UiRect inner, float x, int direction)
    {
        var layout = PrepareLayout();
        float edge = direction < 0 ? layout.ScrollY : BclCompat.BitDecrement(layout.ScrollY + inner.Height);
        int row = Math.Clamp(layout.Block.GetLineAtY(edge) + direction, 0, layout.Block.Lines.Count - 1);
        var line = layout.GetLine(row);
        var hit = line.Map.HitTestCaret(Inside(x, inner.Left, inner.Right) - line.Left, IsWordDrag);
        return layout.Display.ToSource(hit with { Offset = hit.Offset + line.Start });
    }

    private TextCaret DragPastHorizontalEdge(UiRect inner, UiPoint local, int direction)
    {
        float step = Math.Max(1, Font?.LayoutHeight ?? 18);
        float x = direction < 0 ? inner.Left - step : inner.Right + step;
        var hit = GetPointerCaret(new(x, local.Y), preferContainingCell: IsWordDrag);
        if (hit.Offset != Caret.Offset) return hit;

        // Step from the visual caret when the probe still hits the same source offset.
        var display = view.Display.Caret;
        var layout = view.Block;
        int row = layout?.GetLineIndex(display) ?? 0;
        if (layout != null && layout.GetLineIndex(display with { Affinity = hit.Affinity }) != row) return hit;
        var line = view.GetLine(row);
        var next = line.Map.MoveCaret(display with { Offset = display.Offset - line.Start }, direction);
        return view.Display.ToSource(next with { Offset = next.Offset + line.Start });
    }
}
