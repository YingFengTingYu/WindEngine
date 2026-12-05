using System.Globalization;

namespace WindEngine.UI;

public sealed partial class UiMarkdownNode
{
    private int selectionAnchor, caret;
    private int[] boundaries;
    private (UiPointerKind, int)? selectionPointer;
    private UiPoint pressPosition;
    private bool dragged;
    public bool EnableTextSelection { get; set; } = true;
    public bool SelectOnTouchDrag { get; set; }
    public Action<string> CopyRequested { get; set; }
    public string PlainText => document.PlainText;
    public int SelectionStart => Math.Min(selectionAnchor, caret);
    public int SelectionLength => Math.Abs(caret - selectionAnchor);
    public string SelectedText => PlainText.Substring(SelectionStart, SelectionLength);

    public void SelectText(int start, int length)
    {
        if (start < 0 || start > PlainText.Length) throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > PlainText.Length - start) throw new ArgumentOutOfRangeException(nameof(length));
        selectionAnchor = Snap(start, false);
        caret = length == 0 ? selectionAnchor : Snap(start + length, true);
        InvalidateVisual();
    }

    public bool CopySelection()
    {
        if (SelectionLength == 0) return false;
        if (CopyRequested != null) CopyRequested(SelectedText);
        else if (Services?.TextInput is IClipboardHandler clipboard) clipboard.SetClipboardText(SelectedText);
        else return false;
        return true;
    }

    public bool ScrollToHeading(string id)
    {
        if (!TryGetHeadingOffset(id, out var offset)) return false;
        for (var n = Parent; n != null; n = n.Parent)
        {
            if (n is not UiScrollViewNode scroll) continue;
            float scale = scroll.GetAbsoluteTransform().ScaleY;
            if (scale <= 0) return false;
            var point = LocalToAbsolute(new UiPoint(0, offset));
            scroll.SetScrollOffset(scroll.ScrollX, scroll.ScrollY + (point.Y - scroll.GetAbsoluteBounds().Top) / scale);
            return true;
        }
        return false;
    }

    public bool TryGetHeadingOffset(string id, out float offset)
    {
        offset = 0;
        return id != null && flow != null && flow.Headings.TryGetValue(id.TrimStart('#'), out offset);
    }

    private void ResetSelection()
    {
        boundaries = null;
        selectionPointer = null;
        selectionAnchor = caret = 0;
        dragged = false;
    }

    private int Snap(int index, bool forward)
    {
        boundaries ??= [.. StringInfo.ParseCombiningCharacters(PlainText), PlainText.Length];
        int pos = Array.BinarySearch(boundaries, index);
        if (pos >= 0) return boundaries[pos];
        return boundaries[forward ? ~pos : Math.Max(0, ~pos - 1)];
    }

    private static float PrefixWidth(UiMarkdownLayout.Run run, int chars)
    {
        if (chars <= 0) return 0;
        if (chars >= run.Length) return run.Bounds.Width;
        return run.Image == null ? run.Font.StringWidth(run.Text[..chars]) * run.Scale : run.Bounds.Width;
    }

    private int HitText(UiPoint point)
    {
        if (flow == null || flow.Runs.Count == 0) return 0;
        UiMarkdownLayout.Run closest = null;
        double best = double.PositiveInfinity;
        foreach (var run in flow.Runs)
        {
            var b = run.VisibleBounds;
            if (b.Width <= 0 || b.Height <= 0) continue;
            float dy = Math.Max(0, Math.Max(b.Top - point.Y, point.Y - b.Bottom));
            float dx = Math.Max(0, Math.Max(b.Left - point.X, point.X - b.Right));
            double distance = (double)dy * dy + (double)dx * dx;
            if (distance >= best) continue;
            closest = run;
            best = distance;
            if (distance == 0) break;
        }
        if (closest == null) return 0;
        float x = point.X - closest.Bounds.Left;
        if (x <= 0) return closest.Start;
        if (x >= closest.Bounds.Width) return closest.Start + closest.Length;
        if (closest.Image != null) return x < closest.Bounds.Width / 2 ? closest.Start : closest.Start + closest.Length;
        var breaks = StringInfo.ParseCombiningCharacters(closest.Text);
        int low = 0, high = breaks.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            int after = mid + 1 == breaks.Length ? closest.Length : breaks[mid + 1];
            float center = (PrefixWidth(closest, breaks[mid]) + PrefixWidth(closest, after)) * .5f;
            if (x < center) high = mid; else low = mid + 1;
        }
        return closest.Start + (low == breaks.Length ? closest.Length : breaks[low]);
    }

    internal bool CanDragSelection(UiPointerKind kind) => EnableTextSelection && (kind != UiPointerKind.Touch || SelectOnTouchDrag);

    private bool TrackSelection(UiPointerEvent e)
    {
        var pointer = (e.Kind, e.PointerId);
        if (e.Phase == UiPointerPhase.Down && e.Button == UiPointerButton.Primary && CanDragSelection(e.Kind))
        {
            selectionPointer = pointer;
            pressPosition = e.Position;
            dragged = false;
            caret = HitText(AbsoluteToLocal(e.Position));
            if (Services?.KeyDown?[(int)KeyCode.Shift] != true) selectionAnchor = caret;
            InvalidateVisual();
            return false;
        }
        if (selectionPointer != pointer) return false;
        if (e.Phase == UiPointerPhase.Cancel) { selectionPointer = null; return false; }
        if (e.Phase is not (UiPointerPhase.Move or UiPointerPhase.Up)) return false;
        var delta = new UiPoint(e.Position.X - pressPosition.X, e.Position.Y - pressPosition.Y);
        dragged |= delta.X * delta.X + delta.Y * delta.Y >= 9;
        if (dragged) { caret = HitText(AbsoluteToLocal(e.Position)); InvalidateVisual(); }
        if (e.Phase == UiPointerPhase.Up) selectionPointer = null;
        return dragged;
    }

    protected internal override bool OnPointerEvent(UiInputRouter router, UiPointerEvent e)
    {
        TrackSelection(e);
        return CanDragSelection(e.Kind) && e.Phase != UiPointerPhase.Wheel && (selectionPointer != null || e.Button == UiPointerButton.Primary);
    }

    protected internal override bool OnKeyDown(UiInputRouter router, KeyCode key)
    {
        if (!EnableTextSelection) return false;
        if (Services?.KeyDown?[(int)KeyCode.Control] == true)
        {
            if (key == (KeyCode)'A') { SelectText(0, PlainText.Length); return true; }
            if (key == (KeyCode)'C' || key == KeyCode.Insert) return CopySelection();
        }
        if (Services?.KeyDown?[(int)KeyCode.Shift] != true) return false;
        switch (key)
        {
            case KeyCode.Left: caret = Snap(Math.Max(0, caret - 1), false); break;
            case KeyCode.Right: caret = Snap(Math.Min(PlainText.Length, caret + 1), true); break;
            case KeyCode.Home: caret = 0; break;
            case KeyCode.End: caret = PlainText.Length; break;
            default: return false;
        }
        InvalidateVisual();
        return true;
    }

    private void DrawSelection(Graphics g, UiMarkdownLayout.Run run)
    {
        int a = Math.Max(SelectionStart, run.Start) - run.Start;
        int b = Math.Min(SelectionStart + SelectionLength, run.Start + run.Length) - run.Start;
        if (b <= a) return;
        float x = PrefixWidth(run, a), width = PrefixWidth(run, b) - x;
        UiImageDrawing.FillRectMatrix(g, LocalToAbsolute(new UiRect(run.Bounds.Left + x, run.Bounds.Top, width, run.Bounds.Height)), Style.SelectionColor);
    }
}
