using System.Diagnostics;

namespace WindEngine.UI;

public sealed partial class UiInputRouter
{
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private readonly HashSet<(UiPointerKind Kind, int Id, UiPointerButton Button)> popupReleases = [];
    private enum ContextTrigger { ButtonOrKey, TouchHold }
    private UiNode holdTarget, tipCandidate;
    private UiPointerEvent holdEvent;
    private int holdRevision;
    private double holdStarted, tipStarted;
    private bool mouseInput, heldTip;
    private UiPopupLayerNode tipLayer;
    public double ToolTipDelaySeconds { get; set; } = 0.45;
    public double LongPressSeconds { get; set; } = 0.55;

    private bool ServicesShiftDown() => RootNode.Services?.KeyDown?[(int)KeyCode.Shift] == true;
    private static UiNode WithPopup(UiNode node, bool menuOnly)
    {
        for (; node != null; node = node.Parent)
            if (node.ContextMenu != null || node is UiTextInputNode || !menuOnly && node.ToolTip != null) return node;
        return null;
    }
    private bool ShowContext(UiNode target, UiPoint? point, ContextTrigger trigger = ContextTrigger.ButtonOrKey)
    {
        var owner = WithPopup(target, true);
        if (owner?.ContextMenu is { } custom) return custom.Open(this, owner, point);
        return owner is UiTextInputNode editor && ShowTextEditMenu(editor, point, trigger == ContextTrigger.TouchHold);
    }
    private bool BeginPopupPointer(UiNode target, UiPointerEvent e)
    {
        if (e.Kind != UiPointerKind.Touch) holdTarget = null;
        if (e.Kind != UiPointerKind.Touch && e.Button == UiPointerButton.Secondary && ShowContext(target, e.Position))
        {
            popupReleases.Add((e.Kind, e.PointerId, e.Button));
            return true;
        }
        if (e.Kind == UiPointerKind.Touch && e.IsPrimary && WithPopup(target, false) != null)
        {
            holdTarget = target;
            holdEvent = e;
            holdStarted = Now;
            holdRevision = target.PointerCaptureRevision;
        }
        return false;
    }

    private bool TrackPopupPointer(UiPointerEvent e)
    {
        mouseInput = e.Kind == UiPointerKind.Mouse;
        if (e.Phase == UiPointerPhase.Down) ClearTip();
        if (e.Kind == UiPointerKind.Touch && holdEvent.PointerId == e.PointerId)
        {
            float dx = e.Position.X - holdEvent.Position.X, dy = e.Position.Y - holdEvent.Position.Y;
            if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel || dx * dx + dy * dy > 64)
            {
                holdTarget = null;
                if (heldTip) ClearTip();
            }
        }
        if (e.Phase == UiPointerPhase.Cancel) return popupReleases.RemoveWhere(x => x.Kind == e.Kind && x.Id == e.PointerId) > 0;
        return e.Phase == UiPointerPhase.Up && popupReleases.Remove((e.Kind, e.PointerId, e.Button));
    }
    private void ResetPopupPointers(UiPointerKind kind)
    {
        popupReleases.RemoveWhere(key => key.Kind == kind);
        if (kind == UiPointerKind.Touch) holdTarget = null;
        ClearTip();
    }

    internal void UpdatePopups(double now)
    {
        if (holdTarget != null && now - holdStarted >= LongPressSeconds)
        {
            var target = holdTarget;
            holdTarget = null;
            var key = (holdEvent.Kind, holdEvent.PointerId);
            if (target.PointerCaptureRevision == holdRevision && pointerCaptures.TryGetValue(key, out var capture) &&
                capture.Node == target && RootNode.HitTest(holdEvent.Position) == target)
            {
                var owner = WithPopup(target, false);
                bool isMenu = owner?.ContextMenu != null || owner is UiTextInputNode;
                bool shown = isMenu ? ShowContext(owner, holdEvent.Position, ContextTrigger.TouchHold) : ShowTip(owner);
                if (shown)
                {
                    heldTip = !isMenu;
                    pointerCaptures.Remove(key);
                    pendingDragScrolls.Remove(key);
                    var cancel = holdEvent with { Phase = UiPointerPhase.Cancel };
                    target.NotifyPointerEvent(cancel);
                    target.OnPointerEvent(this, cancel);
                    popupReleases.Add((holdEvent.Kind, holdEvent.PointerId, holdEvent.Button));
                }
            }
        }
        if (heldTip && IsInputReachable(tipCandidate)) return;
        UiNode next = FocusVisible ? GetValidFocus() : mouseInput && pointerCaptures.Count == 0 ? HoveredNode : null;
        while (next != null && next.ToolTip == null) next = next.Parent;
        if (next != null && !IsInputReachable(next)) next = null;
        if (next != tipCandidate)
        {
            ClearTip();
            tipCandidate = next;
            tipStarted = now;
        }
        if (next != null && now - tipStarted >= ToolTipDelaySeconds) ShowTip(next);
    }

    private bool IsInputReachable(UiNode node)
    {
        for (; node != null; node = node.Parent)
        {
            if (!node.Visible || !node.Enabled) return false;
            if (node == RootNode) return true;
        }
        return false;
    }
    private bool ShowTip(UiNode owner)
    {
        if (owner?.ToolTip == null) return false;
        var layer = UiPopupLayerNode.Find(this, owner);
        if (layer == null || layer.HasModal) return false;
        if (tipLayer != layer) tipLayer?.HideTip();
        tipLayer = layer;
        tipCandidate = owner;
        layer.DisplayTip(owner, owner.ToolTip);
        return layer.VisibleToolTip == owner.ToolTip;
    }

    private void ClearTip()
    {
        tipLayer?.HideTip();
        tipCandidate = null;
        tipLayer = null;
        heldTip = false;
    }
}
