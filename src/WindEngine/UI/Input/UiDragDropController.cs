using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Overlays;

namespace WindEngine.UI.Input;

internal sealed class UiDragDropController(UiInputRouter router, UiPointerCapture captures, UiPopupManager popups)
{
    private sealed record DragPress(UiNode Source, int Revision, UiPointerEvent Down);
    private sealed record DragSession(UiNode Source, int Revision, UiDragDropBehavior Behavior, object Payload, UiNode Scope);

    private DragPress dragPress;
    private DragSession dragSession;
    private (UiPointerKind Kind, int Id)? dragPointer;
    private UiNode highlightedDropTarget;
    private UiPoint dragPosition;

    internal bool HasPointer => dragPointer.HasValue;
    internal UiNode GetTouchSource(int id) => dragPointer == (UiPointerKind.Touch, id) ? dragSession?.Source : null;

    internal void FocusChanged()
    {
        if (dragSession != null && dragPointer == null) UpdateDragDrop();
    }

    internal void Reset()
    {
        dragPointer = null;
        dragPress = null;
        EndDrag();
    }

    internal void BeginDragPress(UiNode target, UiPointerEvent e)
    {
        if (e.Button != UiPointerButton.Primary)
        {
            return;
        }

        if (dragPointer == null)
        {
            EndDrag();
        }

        if (dragPress != null && (dragPress.Down.Kind, dragPress.Down.PointerId) == (e.Kind, e.PointerId))
        {
            dragPress = null;
        }

        UiNode source = FindDragSource(target);
        if (source != null && dragPointer == null && dragPress == null)
        {
            dragPress = new DragPress(source, source.InteractionRevision, e);
        }
    }

    internal bool TrackActiveDragPointer(UiPointerEvent e)
    {
        if (dragPointer != (e.Kind, e.PointerId))
        {
            return false;
        }

        if (e.Phase == UiPointerPhase.Up && e.Button == UiPointerButton.Primary || e.Phase == UiPointerPhase.Cancel)
        {
            dragPointer = null;
            UiDropContext? drop = e.Phase == UiPointerPhase.Up ? FindDrop(router.RootNode.HitTest(e.Position), e.Position) : null;
            CompleteDrop(drop);
        }
        else if (e.Phase == UiPointerPhase.Move)
        {
            dragPosition = e.Position;
            UpdateDragDrop();
        }

        return true;
    }

    internal bool TryStartPointerDrag(UiPointerCapture.Capture capture, UiPointerEvent e)
    {
        if (dragPress == null || (dragPress.Down.Kind, dragPress.Down.PointerId) != (e.Kind, e.PointerId))
        {
            return false;
        }

        if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel)
        {
            dragPress = null;
            return false;
        }

        float dx = e.Position.X - dragPress.Down.Position.X;
        float dy = e.Position.Y - dragPress.Down.Position.Y;
        float threshold = e.Kind == UiPointerKind.Touch ? 10f : 5f;
        if (e.Phase != UiPointerPhase.Move || dx * dx + dy * dy < threshold * threshold)
        {
            return false;
        }

        DragPress press = dragPress;
        dragPress = null;
        if (press.Source.InteractionRevision != press.Revision || !press.Source.ContainsNode(capture.Node) || !TryStartDrag(press.Source))
        {
            return false;
        }

        if (!captures.IsCurrent((e.Kind, e.PointerId), capture))
        {
            EndDrag();
            return true;
        }

        dragPointer = (e.Kind, e.PointerId);
        dragPosition = e.Position;
        popups.ClearTip();
        captures.Cancel(dragPointer.Value, capture, e);
        UpdateDragDrop();
        return true;
    }

    internal bool HandleDragCommand(UiCommand command)
    {
        if (dragSession != null && command is UiCommand.Cancel or UiCommand.Back)
        {
            EndDrag();
            return true;
        }

        if (command != UiCommand.Activate)
        {
            return false;
        }

        if (dragPointer != null)
        {
            return true;
        }

        UiNode focus = router.GetValidFocus();
        if (dragSession != null)
        {
            UiNode source = dragSession.Source;
            UiDropContext? drop = FindDrop(focus, null);
            if (drop.HasValue || focus == source)
            {
                CompleteDrop(drop);
            }

            return true;
        }

        if (!TryStartDrag(FindDragSource(focus)))
        {
            return false;
        }

        dragPress = null;
        UpdateDragDrop();
        return true;
    }

    private bool TryStartDrag(UiNode source)
    {
        if (source?.DragDrop is not { CreatePayload: { } create } behavior) return false;
        UiNode scope = router.ActiveScope;
        if (scope == null || !scope.ContainsNode(source) || !router.IsInputReachable(source))
        {
            return false;
        }

        int revision = source.InteractionRevision;
        object payload = create();
        if (payload == null || source.InteractionRevision != revision || source.DragDrop != behavior)
        {
            return false;
        }

        dragSession = new DragSession(source, revision, behavior, payload, scope);
        return true;
    }

    internal void UpdateDragDrop()
    {
        if (dragPress != null && !captures.Contains((dragPress.Down.Kind, dragPress.Down.PointerId)))
        {
            dragPress = null;
        }

        if (dragSession == null)
        {
            return;
        }

        bool pointer = dragPointer.HasValue;
        UiNode hit = pointer ? router.RootNode.HitTest(dragPosition) : router.GetValidFocus();
        SetDropHighlight(FindDrop(hit, pointer ? dragPosition : null)?.Target);
    }

    private UiDropContext? FindDrop(UiNode target, UiPoint? position)
    {
        DragSession session = dragSession;
        if (session == null)
        {
            return null;
        }

        if (session.Source.InteractionRevision != session.Revision || session.Source.DragDrop != session.Behavior ||
            !router.IsInputReachable(session.Source) || router.ActiveScope != session.Scope)
        {
            EndDrag();
            return null;
        }

        for (UiNode node = target; node != null && session.Scope.ContainsNode(node); node = node.Parent)
        {
            if (node != session.Source && node.DragDrop is { Dropped: not null } behavior && router.IsInputReachable(node))
            {
                int revision = node.InteractionRevision;
                UiDropContext drop = new UiDropContext(session.Source, node, session.Payload, position);
                if (behavior.CanDrop?.Invoke(drop) != false && dragSession == session &&
                    node.InteractionRevision == revision && node.DragDrop == behavior && router.IsInputReachable(node) &&
                    session.Source.InteractionRevision == session.Revision && router.IsInputReachable(session.Source))
                {
                    return drop;
                }
            }
        }

        return null;
    }

    private void CompleteDrop(UiDropContext? drop)
    {
        EndDrag();
        if (drop is UiDropContext target)
        {
            target.Target.DragDrop?.Dropped?.Invoke(target);
        }
    }

    private void EndDrag()
    {
        dragSession = null;
        SetDropHighlight(null);
    }

    internal void CancelPointerDrag(UiPointerKind kind)
    {
        if (dragPress?.Down.Kind == kind)
        {
            dragPress = null;
        }

        if (dragPointer?.Kind == kind)
        {
            dragPointer = null;
            EndDrag();
        }
    }

    private void SetDropHighlight(UiNode target)
    {
        if (target != highlightedDropTarget)
        {
            highlightedDropTarget?.SetDropTarget(false);
            highlightedDropTarget = target;
            highlightedDropTarget?.SetDropTarget(true);
        }
    }

    private static UiNode FindDragSource(UiNode node)
    {
        while (node != null && node.DragDrop?.CreatePayload == null)
        {
            node = node.Parent;
        }

        return node;
    }
}
