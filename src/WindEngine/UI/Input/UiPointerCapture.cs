using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Input;

internal sealed class UiPointerCapture(UiInputRouter router)
{
    internal readonly record struct Capture(UiNode Node, UiPointerButton Button, int Revision, int Sequence, long TouchId, bool IsPrimary);
    private readonly record struct PendingDragScroll(UiScrollViewNode ScrollView, UiPoint StartPosition, double StartTimestampSeconds, bool Nested);

    private readonly Dictionary<(UiPointerKind Kind, int Id), Capture> captures = new();
    private readonly Dictionary<(UiPointerKind Kind, int Id), PendingDragScroll> pendingDragScrolls = new();
    private readonly Dictionary<int, UiPoint> activeTouchPositions = new();
    private int sequence;

    private IReadOnlyDictionary<int, UiPoint> positions;
    internal IReadOnlyDictionary<int, UiPoint> ActiveTouchPositions =>
        positions ??= new System.Collections.ObjectModel.ReadOnlyDictionary<int, UiPoint>(activeTouchPositions);
    internal UiNode HoveredNode { get; private set; }
    internal int Count => captures.Count;

    internal void TrackTouch(UiPointerEvent e)
    {
        if (e.Kind != UiPointerKind.Touch) return;
        if (e.Phase == UiPointerPhase.Down || e.Phase == UiPointerPhase.Move && activeTouchPositions.ContainsKey(e.PointerId))
            activeTouchPositions[e.PointerId] = e.Position;
        else if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel)
            activeTouchPositions.Remove(e.PointerId);
    }

    internal Capture Begin(UiNode target, UiPointerEvent e)
    {
        var capture = new Capture(target, e.Button, target.InteractionRevision, ++sequence, e.TouchId, e.IsPrimary);
        captures[(e.Kind, e.PointerId)] = capture;
        PreparePointerDragScroll(target, e);
        return capture;
    }

    internal bool TryGet((UiPointerKind Kind, int Id) pointer, out Capture capture) => captures.TryGetValue(pointer, out capture);
    internal bool Contains((UiPointerKind Kind, int Id) pointer) => captures.ContainsKey(pointer);
    internal bool IsCurrent((UiPointerKind Kind, int Id) pointer, Capture capture) =>
        captures.TryGetValue(pointer, out var current) && current.Sequence == capture.Sequence;

    internal void Release((UiPointerKind Kind, int Id) pointer)
    {
        captures.Remove(pointer);
        pendingDragScrolls.Remove(pointer);
    }

    internal void Cancel((UiPointerKind Kind, int Id) pointer, Capture capture, UiPointerEvent e)
    {
        if (!IsCurrent(pointer, capture)) return;
        Release(pointer);
        router.DispatchPointer(capture.Node, e with { Phase = UiPointerPhase.Cancel, Button = capture.Button });
    }

    internal void CancelAll(UiPointerKind kind)
    {
        if (kind == UiPointerKind.Touch) activeTouchPositions.Clear();
        if (kind == UiPointerKind.Mouse) UpdateHover(null);
        if (captures.Count == 0) return;

        // A callback can close the root or start a new capture with the same pointer id.
        foreach (var (pointer, capture) in captures.ToArray())
        {
            if (pointer.Kind != kind) continue;
            Cancel(pointer, capture, new UiPointerEvent(kind, pointer.Id, UiPoint.Zero, UiPoint.Zero,
                capture.Button, UiPointerPhase.Cancel, 0, capture.IsPrimary) { TouchId = capture.TouchId });
        }
    }

    internal void UpdateHover(UiNode newHoveredNode)
    {
        if (HoveredNode == newHoveredNode)
        {
            return;
        }

        var previous = HoveredNode;
        HoveredNode = null;
        previous?.SetHovered(false);
        if (HoveredNode != null || newHoveredNode == null || !router.IsInputReachable(newHoveredNode)) return;
        HoveredNode = newHoveredNode;
        newHoveredNode.SetHovered(true);
    }

    private void PreparePointerDragScroll(UiNode target, UiPointerEvent e)
    {
        var pointer = (e.Kind, e.PointerId);
        pendingDragScrolls.Remove(pointer);
        if (e.Button != UiPointerButton.Primary) return;

        UiScrollViewNode nearest = FindDragScrollView(target);
        if (nearest == null) return;

        nearest.StopScrollMomentum();
        UiScrollViewNode outer = FindDragScrollView(nearest.Parent);
        bool nested = outer != null;
        if ((!nested && nearest == target) || !AllowsAncestorDragScroll(target, e.Kind)) return;

        for (; outer != null; outer = FindDragScrollView(outer.Parent))
        {
            outer.StopScrollMomentum();
        }

        pendingDragScrolls[pointer] = new PendingDragScroll(nearest, e.Position, e.TimestampSeconds, nested);
    }

    internal bool IsPointerDragScrollPending((UiPointerKind Kind, int Id) pointer) => pendingDragScrolls.ContainsKey(pointer);

    private static UiScrollViewNode FindDragScrollView(UiNode node)
    {
        for (UiNode current = node; current != null; current = current.Parent)
        {
            if (current is UiScrollViewNode scrollView && scrollView.CanStartPointerDragScroll())
            {
                return scrollView;
            }
        }

        return null;
    }

    private static bool AllowsAncestorDragScroll(UiNode node, UiPointerKind kind)
    {
        if (node.SuppressesAncestorDragScroll || node is UiSliderNode or UiTextInputNode) return false;
        for (var n = node; n != null; n = n.Parent)
            if (n is UiMarkdownNode markdown) return !markdown.CanDragSelection(kind);
        return true;
    }

    internal void TryStartPointerDragScroll(UiPointerEvent e, ref Capture capture)
    {
        var pointer = (e.Kind, e.PointerId);
        if (!pendingDragScrolls.TryGetValue(pointer, out PendingDragScroll pending)) return;

        UiScrollViewNode scrollView = pending.Nested
            ? ChooseNestedDragScrollView(pending.ScrollView, pending.StartPosition, e.Position)
            : pending.ScrollView;
        if (scrollView == null || !scrollView.CanStartPointerDragScroll() || !ShouldStartDragScroll(scrollView, pending.StartPosition, e.Position, e.Kind))
        {
            return;
        }

        pendingDragScrolls.Remove(pointer);
        var previous = capture.Node;
        capture = capture with { Node = scrollView, Revision = scrollView.InteractionRevision, Sequence = ++sequence };
        captures[pointer] = capture;
        if (previous != scrollView)
        {
            router.DispatchPointer(previous, e with { Phase = UiPointerPhase.Cancel, Button = UiPointerButton.Primary });
        }

        if (IsCurrent(pointer, capture))
            scrollView.BeginPointerDragScroll(pointer, pending.StartPosition, pending.StartTimestampSeconds);
    }

    private static UiScrollViewNode ChooseNestedDragScrollView(UiScrollViewNode nearest, UiPoint start, UiPoint position)
    {
        float deltaX = start.X - position.X;
        float deltaY = start.Y - position.Y;
        bool horizontal = Math.Abs(deltaX) > Math.Abs(deltaY);
        UiOrientation axis = horizontal ? UiOrientation.Horizontal : UiOrientation.Vertical;
        float delta = horizontal ? deltaX : deltaY;
        UiScrollViewNode fallback = null;
        for (UiScrollViewNode view = FindDragScrollView(nearest); view != null; view = FindDragScrollView(view.Parent))
        {
            if (!(horizontal ? view.CanDragScrollX() : view.CanDragScrollY())) continue;
            if (view.CanMoveDragScroll(axis, delta)) return view;
            fallback ??= view;
        }

        // 保留到边界时的回弹，并取消拖拽起点上的点击。
        return fallback;
    }

    private static bool ShouldStartDragScroll(UiScrollViewNode scrollView, UiPoint startPosition, UiPoint position, UiPointerKind pointerKind)
    {
        float deltaX = position.X - startPosition.X;
        float deltaY = position.Y - startPosition.Y;
        float absX = Math.Abs(deltaX);
        float absY = Math.Abs(deltaY);
        float configuredThreshold = pointerKind == UiPointerKind.Touch ? scrollView.TouchDragScrollThreshold : scrollView.DragScrollThreshold;
        float threshold = Math.Max(1f, configuredThreshold);
        bool canScrollX = scrollView.CanDragScrollX();
        bool canScrollY = scrollView.CanDragScrollY();
        if (canScrollY && absY >= threshold && (!canScrollX || absY >= absX))
        {
            return true;
        }

        return canScrollX && absX >= threshold && (!canScrollY || absX > absY);
    }
}
