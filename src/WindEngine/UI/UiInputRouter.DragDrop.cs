namespace WindEngine.UI
{
    public sealed partial class UiInputRouter
    {
        private sealed record DragPress(UiNode Source, int Revision, UiPointerEvent Down);
        private sealed record DragSession(UiNode Source, int Revision, UiDragDropBehavior Behavior, object Payload, UiNode Scope);

        private DragPress dragPress;
        private DragSession dragSession;
        private (UiPointerKind Kind, int Id)? dragPointer;
        private UiNode highlightedDropTarget;
        private UiPoint dragPosition;

        private void BeginDragPress(UiNode target, UiPointerEvent e)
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
                dragPress = new DragPress(source, source.PointerCaptureRevision, e);
            }
        }

        private bool TrackActiveDragPointer(UiPointerEvent e)
        {
            if (dragPointer != (e.Kind, e.PointerId))
            {
                return false;
            }

            if (e.Phase == UiPointerPhase.Up && e.Button == UiPointerButton.Primary || e.Phase == UiPointerPhase.Cancel)
            {
                dragPointer = null;
                pointerCaptures.Remove((e.Kind, e.PointerId));
                pendingDragScrolls.Remove((e.Kind, e.PointerId));
                UiDropContext? drop = e.Phase == UiPointerPhase.Up ? FindDrop(RootNode.HitTest(e.Position), e.Position) : null;
                CompleteDrop(drop);
            }
            else if (e.Phase == UiPointerPhase.Move)
            {
                dragPosition = e.Position;
                UpdateDragDrop();
            }

            return true;
        }

        private bool TryStartPointerDrag(UiNode captured, UiPointerEvent e)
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
            if (press.Source.PointerCaptureRevision != press.Revision || !press.Source.ContainsNode(captured) || !TryStartDrag(press.Source))
            {
                return false;
            }

            dragPointer = (e.Kind, e.PointerId);
            dragPosition = e.Position;
            pendingDragScrolls.Remove(dragPointer.Value);
            ClearTip();
            UiPointerEvent cancel = e with { Phase = UiPointerPhase.Cancel, Button = UiPointerButton.Primary };
            captured.NotifyPointerEvent(cancel);
            captured.OnPointerEvent(this, cancel);
            UpdateDragDrop();
            return true;
        }

        private bool HandleDragCommand(UiCommand command)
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

            UiNode focus = GetValidFocus();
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
            UiNode scope = GetActiveFocusScope() ?? RootNode;
            if (source?.DragDrop is not { CreatePayload: { } create } behavior || !scope.ContainsNode(source) || !IsInputReachable(source))
            {
                return false;
            }

            int revision = source.PointerCaptureRevision;
            object payload = create();
            if (payload == null || source.PointerCaptureRevision != revision || source.DragDrop != behavior)
            {
                return false;
            }

            dragSession = new DragSession(source, revision, behavior, payload, scope);
            return true;
        }

        private void UpdateDragDrop()
        {
            if (dragPress != null && !pointerCaptures.ContainsKey((dragPress.Down.Kind, dragPress.Down.PointerId)))
            {
                dragPress = null;
            }

            if (dragSession == null)
            {
                return;
            }

            bool pointer = dragPointer.HasValue;
            UiNode hit = pointer ? RootNode.HitTest(dragPosition) : GetValidFocus();
            SetDropHighlight(FindDrop(hit, pointer ? dragPosition : null)?.Target);
        }

        private UiDropContext? FindDrop(UiNode target, UiPoint? position)
        {
            DragSession session = dragSession;
            if (session == null)
            {
                return null;
            }

            if (session.Source.PointerCaptureRevision != session.Revision || session.Source.DragDrop != session.Behavior ||
                !IsInputReachable(session.Source) || (GetActiveFocusScope() ?? RootNode) != session.Scope)
            {
                EndDrag();
                return null;
            }

            for (UiNode node = target; node != null && session.Scope.ContainsNode(node); node = node.Parent)
            {
                if (node != session.Source && node.DragDrop is { Dropped: not null } behavior && IsInputReachable(node))
                {
                    int revision = node.PointerCaptureRevision;
                    UiDropContext drop = new UiDropContext(session.Source, node, session.Payload, position);
                    if (behavior.CanDrop?.Invoke(drop) != false && dragSession == session &&
                        node.PointerCaptureRevision == revision && node.DragDrop == behavior && IsInputReachable(node) &&
                        session.Source.PointerCaptureRevision == session.Revision && IsInputReachable(session.Source))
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

        private void CancelPointerDrag(UiPointerKind kind)
        {
            if (dragPress?.Down.Kind == kind)
            {
                dragPress = null;
            }

            if (dragPointer is { } pointer && pointer.Kind == kind)
            {
                pointerCaptures.Remove(pointer);
                pendingDragScrolls.Remove(pointer);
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
}
