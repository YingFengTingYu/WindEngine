using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Text;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Unicode;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Controls;

public sealed partial class UiMarkdownNode
{
    private int selectionAnchor, visualRun = -1;
    private TextCaret caret;
    private int[] boundaries;
    private (UiPointerKind, int)? selectionPointer;
    private UiPoint pressPosition;
    private bool dragged;
    public bool EnableTextSelection { get; set; } = true;
    public bool SelectOnTouchDrag { get; set; }
    public Action<string>? CopyRequested { get; set; }
    public string PlainText => document.PlainText;
    public int SelectionStart => Math.Min(selectionAnchor, caret.Offset);
    public int SelectionLength => Math.Abs(caret.Offset - selectionAnchor);
    public string SelectedText => PlainText.Substring(SelectionStart, SelectionLength);

    public void SelectText(int start, int length)
    {
        if (start < 0 || start > PlainText.Length) throw new ArgumentOutOfRangeException(nameof(start));
        if (length < 0 || length > PlainText.Length - start) throw new ArgumentOutOfRangeException(nameof(length));
        visualRun = -1;
        selectionAnchor = Snap(start, false);
        caret = length == 0 ? new(selectionAnchor) : new(Snap(start + length, true), TextAffinity.Upstream);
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

    public bool TryGetHeadingOffset(string? id, out float offset)
    {
        offset = 0;
        return id != null && flow != null && flow.Headings.TryGetValue(id.TrimStart('#'), out offset);
    }

    private void ResetSelection()
    {
        visualRun = -1;
        boundaries = null;
        selectionPointer = null;
        selectionAnchor = 0;
        caret = default;
        dragged = false;
    }

    private int Snap(int index, bool forward)
    {
        boundaries ??= [.. UnicodeBreaks.Starts(PlainText), PlainText.Length];
        int pos = Array.BinarySearch(boundaries, index);
        if (pos >= 0) return boundaries[pos];
        return boundaries[forward ? ~pos : Math.Max(0, ~pos - 1)];
    }

    private TextCaret HitText(UiPoint point)
    {
        visualRun = -1;
        if (flow == null) return default;
        (float Y, float X) best = (float.PositiveInfinity, float.PositiveInfinity);
        for (int i = 0; i < flow.Runs.Count; i++)
        {
            var b = flow.Runs[i].VisibleBounds;
            if (b.Width <= 0 || b.Height <= 0) continue;
            if (b.Contains(point)) { visualRun = i; break; }
            // A point past the end of a short row still belongs to that row's vertical band.
            float dy = point.Y >= b.Top && point.Y < b.Bottom ? -1 : Math.Max(b.Top - point.Y, point.Y - b.Bottom);
            float dx = Math.Max(0, Math.Max(b.Left - point.X, point.X - b.Right));
            if (dy > best.Y || dy == best.Y && dx >= best.X) continue;
            visualRun = i;
            best = (dy, dx);
        }
        return visualRun < 0 ? default : flow.GetLineHitMap(visualRun).HitTestCaret(point.X);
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
            if (Services?.KeyDown?[(int)KeyCode.Shift] != true) selectionAnchor = caret.Offset;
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

    private TextCaret MoveSelectionVisually(int direction)
    {
        var runs = flow?.Runs;
        if (runs == null || runs.Count == 0) return MoveByGrapheme();
        if ((uint)visualRun >= runs.Count)
        {
            visualRun = runs.FindIndex(r => caret.Offset == (caret.Affinity == TextAffinity.Upstream ? r.TextEnd : r.TextStart));
            if (visualRun < 0) visualRun = runs.FindIndex(r => r.TextStart <= caret.Offset && caret.Offset <= r.TextEnd);
            if (visualRun < 0) return MoveByGrapheme();
        }
        var run = runs[visualRun];
        var next = flow.GetLineHitMap(visualRun).MoveCaret(caret, direction);
        if (next != caret) return next;
        int first = run.FirstOnLine < 0 ? visualRun : run.FirstOnLine;
        int last = run.LastOnLine < 0 ? visualRun : run.LastOnLine;
        // Keep the same row order on both trips across paragraphs with different base directions.
        bool forward = flow.RowsRightToLeft ? direction < 0 : direction > 0;
        int neighbor = forward ? last + 1 : first - 1;
        if ((uint)neighbor >= runs.Count) return caret;
        visualRun = neighbor;
        return flow.GetLineHitMap(neighbor).HitTestCaret(direction < 0 ? float.PositiveInfinity : float.NegativeInfinity);

        TextCaret MoveByGrapheme() => new(Snap(Math.Clamp(caret.Offset + direction, 0, PlainText.Length), direction > 0));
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
            case KeyCode.Left: caret = MoveSelectionVisually(-1); break;
            case KeyCode.Right: caret = MoveSelectionVisually(1); break;
            case KeyCode.Home: caret = default; visualRun = -1; break;
            case KeyCode.End: caret = new(PlainText.Length, TextAffinity.Upstream); visualRun = -1; break;
            default: return false;
        }
        InvalidateVisual();
        return true;
    }

    private readonly record struct SelectionArea(FRect Bounds, bool Exclude = false);

    private bool SelectedRange(UiMarkdownLayout.Run run, out int from, out int to)
    {
        from = Math.Max(SelectionStart, run.Start) - run.Start;
        to = Math.Min(SelectionStart + SelectionLength, run.Start + run.Length) - run.Start;
        return to > from;
    }

    private void DrawTextSelection(DrawingContext g)
    {
        if (SelectionLength == 0 || Style.SelectionColor.Alpha == 0) return;
        var clip = SelectionClip(g);
        var areas = new List<SelectionArea>();
        foreach (var run in flow.Runs)
        {
            if (!SelectedRange(run, out int from, out int to)) continue;
            if (run.Image != null)
            {
                // Inline images receive their selection after the image itself is drawn.
                var imageArea = SelectionBounds(run, run.Bounds, clip);
                if (!imageArea.IsEmpty()) areas.Add(new(imageArea, Exclude: true));
                continue;
            }
            foreach (var span in run.HitMap.Selection(from, to))
            {
                var bounds = new UiRect(run.Bounds.Left + span.Left * run.Scale, run.Bounds.Top,
                    (span.Right - span.Left) * run.Scale, run.Bounds.Height);
                var area = SelectionBounds(run, bounds, clip);
                if (!area.IsEmpty()) areas.Add(new(area));
            }
        }
        DrawSelectionCoverage(g, areas);
    }

    private void DrawImageSelection(DrawingContext g, int index, UiMarkdownLayout.Run run)
    {
        if (SelectionLength == 0 || Style.SelectionColor.Alpha == 0 || !SelectedRange(run, out _, out _)) return;
        var bounds = SelectionBounds(run, run.Bounds, SelectionClip(g));
        if (bounds.IsEmpty()) return;
        List<SelectionArea> areas = null;
        for (int i = index + 1; i <= run.LastOnLine; i++)
        {
            var later = flow.Runs[i];
            if (later.Image == null || !SelectedRange(later, out _, out _)) continue;
            var overlap = SelectionBounds(later, later.Bounds, bounds);
            if (!overlap.IsEmpty()) (areas ??= [new(bounds)]).Add(new(overlap, Exclude: true));
        }
        if (areas == null) FillSelectionArea(g, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        else DrawSelectionCoverage(g, areas);
    }

    private static FRect SelectionClip(DrawingContext g)
    {
        var clip = g.ClippingRectangle;
        clip.Offset(-g.TransX, -g.TransY);
        return clip;
    }

    private FRect SelectionBounds(UiMarkdownLayout.Run run, UiRect bounds, FRect clip)
    {
        if (run.CellClip is { } cell) clip = clip.Intersection(LocalToAbsolute(cell).ToFRect());
        return LocalToAbsolute(bounds).ToFRect().Intersection(clip);
    }

    private void DrawSelectionCoverage(DrawingContext g, List<SelectionArea> areas)
    {
        if (areas.Count == 0) return;
        if (areas.Count == 1)
        {
            var area = areas[0];
            if (!area.Exclude) FillSelectionArea(g, area.Bounds.X, area.Bounds.Y, area.Bounds.Width, area.Bounds.Height);
            return;
        }

        // Sweep the clipped areas so each pixel receives the selection tint at most once.
        var verticalEdges = new List<(double Y, int Area, bool Entering)>(2 * areas.Count);
        for (int i = 0; i < areas.Count; i++)
        {
            var bounds = areas[i].Bounds;
            verticalEdges.Add((bounds.Y, i, true));
            verticalEdges.Add((bounds.Y + bounds.Height, i, false));
        }
        verticalEdges.Sort(static (a, b) => a.Y.CompareTo(b.Y));
        var active = new HashSet<int>();
        var horizontalEdges = new List<(double X, int Draw, int Exclude)>();
        for (int i = 0; i < verticalEdges.Count;)
        {
            double top = verticalEdges[i].Y;
            do
            {
                var edge = verticalEdges[i++];
                if (edge.Entering) active.Add(edge.Area);
                else active.Remove(edge.Area);
            } while (i < verticalEdges.Count && verticalEdges[i].Y == top);
            if (i == verticalEdges.Count || active.Count == 0) continue;
            double bottom = verticalEdges[i].Y;
            horizontalEdges.Clear();
            foreach (int index in active)
            {
                var area = areas[index];
                int draw = area.Exclude ? 0 : 1, exclude = area.Exclude ? 1 : 0;
                horizontalEdges.Add((area.Bounds.X, draw, exclude));
                horizontalEdges.Add((area.Bounds.X + area.Bounds.Width, -draw, -exclude));
            }
            horizontalEdges.Sort(static (a, b) => a.X.CompareTo(b.X));
            double start = 0;
            int selected = 0, excluded = 0;
            for (int j = 0; j < horizontalEdges.Count;)
            {
                double x = horizontalEdges[j].X;
                bool wasCovered = selected > 0 && excluded == 0;
                do
                {
                    var edge = horizontalEdges[j++];
                    selected += edge.Draw;
                    excluded += edge.Exclude;
                } while (j < horizontalEdges.Count && horizontalEdges[j].X == x);
                bool covered = selected > 0 && excluded == 0;
                if (covered && !wasCovered) start = x;
                else if (wasCovered && !covered) FillSelectionArea(g, start, top, x - start, bottom - top);
            }
        }
    }

    private void FillSelectionArea(DrawingContext g, double x, double y, double width, double height) =>
        UiImageDrawing.FillRectMatrix(g, new((float)x, (float)y, (float)width, (float)height), Style.SelectionColor);
}
