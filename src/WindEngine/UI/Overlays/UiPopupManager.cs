using WindEngine.Input;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;

namespace WindEngine.UI.Overlays;

internal sealed class UiPopupManager(UiInputRouter router, UiPointerCapture captures)
{
    private UiNode RootNode => router.RootNode;
    private UiTextEditMenu textEditPopup;
    private readonly HashSet<(UiPointerKind Kind, int Id, UiPointerButton Button)> popupReleases = [];
    private enum ContextTrigger { ButtonOrKey, TouchHold }
    private UiNode holdTarget, tipCandidate;
    private UiPointerEvent holdEvent;
    private int holdRevision;
    private double holdStarted, tipStarted;
    private bool mouseInput, heldTip;
    private UiPopupLayerNode tipLayer;
    internal double ToolTipDelaySeconds { get; set; } = 0.45;
    internal double LongPressSeconds { get; set; } = 0.55;

    internal UiNode HitTest(UiPoint point) => textEditPopup?.HitTest(point) ?? RootNode.HitTest(point);

    internal UiNode HitTestDown(UiPointerEvent e)
    {
        UiNode target = HitTest(e.Position);
        if (textEditPopup != null && (e.Button != UiPointerButton.Primary || target == null || !textEditPopup.ContainsNode(target)))
        {
            CloseTextEditMenu();
            return HitTest(e.Position);
        }
        return target;
    }

    internal bool HandleCommand(UiCommand command)
    {
        if (command is UiCommand.Back or UiCommand.Cancel && CloseTextEditMenu()) return true;
        if (textEditPopup?.HandleCommand(router, command) == true) return true;
        return command == UiCommand.ContextMenu && ShowContext(router.GetValidFocus(), null);
    }

    internal bool HandleKeyDown(KeyCode key)
    {
        if (key == KeyCode.Escape && CloseTextEditMenu()) return true;
        UiCommand? menuCommand = key switch
        {
            KeyCode.Up => UiCommand.MoveUp,
            KeyCode.Down => UiCommand.MoveDown,
            KeyCode.Return => UiCommand.Activate,
            _ => null,
        };
        if (menuCommand is { } action && textEditPopup?.HandleCommand(router, action) == true) return true;
        return (key == KeyCode.Apps || key == KeyCode.F10 && RootNode.Services?.KeyDown?[(int)KeyCode.Shift] == true)
            && ShowContext(router.GetValidFocus(), null);
    }

    private static UiNode WithPopup(UiNode node, bool menuOnly)
    {
        for (; node != null; node = node.Parent)
            if (node.ContextMenu != null || node is UiTextInputNode || !menuOnly && node.ToolTip != null) return node;
        return null;
    }

    private bool ShowContext(UiNode target, UiPoint? point, ContextTrigger trigger = ContextTrigger.ButtonOrKey)
    {
        var owner = WithPopup(target, true);
        if (owner?.ContextMenu is { } custom) return custom.Open(router, owner, point);
        return owner is UiTextInputNode editor && ShowTextEditMenu(editor, point, trigger == ContextTrigger.TouchHold);
    }

    internal bool BeginPopupPointer(UiNode target, UiPointerEvent e)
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
            holdStarted = UiRoot.GetInputTimestampSeconds();
            holdRevision = target.PointerCaptureRevision;
        }
        return false;
    }

    internal bool TrackPopupPointer(UiPointerEvent e)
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
        if (popupReleases.Count == 0) return false;
        if (e.Phase == UiPointerPhase.Cancel) return CancelRelease(e.Kind, e.PointerId);
        return e.Phase == UiPointerPhase.Up && popupReleases.Remove((e.Kind, e.PointerId, e.Button));
    }

    private bool CancelRelease(UiPointerKind kind, int? id = null) =>
        popupReleases.RemoveWhere(key => key.Kind == kind && (!id.HasValue || key.Id == id)) > 0;

    internal void ResetPopupPointers(UiPointerKind kind)
    {
        if (popupReleases.Count > 0) CancelRelease(kind);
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
            if (target.PointerCaptureRevision == holdRevision && captures.TryGet(key, out var capture) &&
                capture.Node == target && RootNode.HitTest(holdEvent.Position) == target)
            {
                var owner = WithPopup(target, false);
                bool isMenu = owner?.ContextMenu != null || owner is UiTextInputNode;
                bool shown = isMenu ? ShowContext(owner, holdEvent.Position, ContextTrigger.TouchHold) : ShowTip(owner);
                if (shown && captures.IsCurrent(key, capture))
                {
                    heldTip = !isMenu;
                    popupReleases.Add((holdEvent.Kind, holdEvent.PointerId, holdEvent.Button));
                    captures.Cancel(key, capture, holdEvent);
                }
            }
        }
        if (heldTip && router.IsInputReachable(tipCandidate)) return;
        UiNode next = router.FocusVisible ? router.GetValidFocus() : mouseInput && router.CapturedPointerCount == 0 ? router.HoveredNode : null;
        while (next != null && next.ToolTip == null) next = next.Parent;
        if (next != null && !router.IsInputReachable(next)) next = null;
        if (next != tipCandidate)
        {
            ClearTip();
            tipCandidate = next;
            tipStarted = now;
        }
        if (next != null && now - tipStarted >= ToolTipDelaySeconds) ShowTip(next);
    }

    private bool ShowTip(UiNode owner)
    {
        if (owner?.ToolTip == null) return false;
        var layer = UiPopupLayerNode.Find(router, owner);
        if (layer == null || layer.HasModal) return false;
        if (tipLayer != layer) tipLayer?.HideTip();
        tipLayer = layer;
        tipCandidate = owner;
        layer.DisplayTip(owner, owner.ToolTip);
        return layer.VisibleToolTip == owner.ToolTip;
    }

    internal void ClearTip()
    {
        tipLayer?.HideTip();
        tipCandidate = null;
        tipLayer = null;
        heldTip = false;
    }

    internal void ShowTouchSelectionMenu(UiTextInputNode editor)
    {
        if (router.FocusedNode != editor || editor.ContextMenu != null || !editor.HasEditSelection) return;
        // No point hit-test: a completed drag already owns the exact range.
        ShowTextEditMenu(editor, null, touch: true);
    }

    private bool ShowTextEditMenu(UiTextInputNode editor, UiPoint? point, bool touch)
    {
        CloseTextEditMenu();
        if (editor.IsComposing || !router.CanFocus(editor) || editor.Font == null) return false;
        if (router.FocusedNode != editor) router.SetFocus(editor, false);
        if (!editor.PrepareEditMenu(point, touch)) return false;
        textEditPopup = RootNode.Add(new UiTextEditMenu(editor, touch, point, () => CloseTextEditMenu()));
        textEditPopup.UpdatePlacement(router);
        return true;
    }

    internal bool CloseTextEditMenu()
    {
        if (textEditPopup == null) return false;
        var old = textEditPopup;
        textEditPopup = null;
        RootNode.RemoveChild(old);
        return true;
    }

    internal void UpdateTextEditMenu()
    {
        if (textEditPopup == null) return;
        if (router.FocusedNode != textEditPopup.Editor || !router.IsInputReachable(textEditPopup.Editor) ||
            textEditPopup.Editor.IsComposing || !RootNode.ContainsNode(textEditPopup))
        {
            CloseTextEditMenu();
            return;
        }
        textEditPopup.UpdatePlacement(router);
    }
}
