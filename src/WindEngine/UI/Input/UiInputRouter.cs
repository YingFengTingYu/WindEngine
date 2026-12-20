using WindEngine.Input;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

namespace WindEngine.UI.Input;

public sealed class UiInputRouter
{
    private UiTouchContacts directTouches;
    internal UiTouchContacts DirectTouches => directTouches ??= new();
    private readonly UiFocusManager focus;
    private readonly UiPointerCapture captures;
    private readonly UiPopupManager popups;
    private readonly UiDragDropController drag;

    public UiInputRouter(UiNode rootNode)
    {
        RootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
        focus = new UiFocusManager(this);
        captures = new UiPointerCapture(this);
        popups = new UiPopupManager(this, captures);
        drag = new UiDragDropController(this, captures, popups);
    }

    public UiNode RootNode { get; }
    public UiNode? FocusedNode => focus.FocusedNode;
    public UiNode? HoveredNode => captures.HoveredNode;
    public bool FocusVisible => focus.FocusVisible;
    public int CapturedPointerCount => captures.Count + (drag.HasPointer ? 1 : 0);
    public double ToolTipDelaySeconds { get => popups.ToolTipDelaySeconds; set => popups.ToolTipDelaySeconds = value; }
    public double LongPressSeconds { get => popups.LongPressSeconds; set => popups.LongPressSeconds = value; }

    public bool CanFocus(UiNode? node) => focus.CanFocus(node);
    public void SetFocus(UiNode? node) => focus.SetFocus(node);
    public void SetFocus(UiNode? node, bool bringIntoView) => focus.SetFocus(node, bringIntoView);
    public void SetFocusVisible(bool visible) => focus.SetFocusVisible(visible);
    public bool FocusDefault() => focus.FocusDefault();
    public bool FocusDefault(UiNode scope) => focus.FocusDefault(scope);
    public bool HitTestVisibleAt(UiPoint point) => HitTest(point) != null;
    internal UiNode HitTest(UiPoint point) => popups.HitTest(point);

    internal Func<bool> IsActiveRoot { get; set; }
    internal Func<bool> RequestTextFocus { get; set; }
    internal Func<UiNode> PageProvider { get; set; }
    internal UiNode Page => PageProvider == null ? RootNode : PageProvider();
    internal UiNode Modal => UiInputScope.FindModal(Page);
    public UiNode? ActiveScope => focus.ActiveScope;
    internal UiNode GetValidFocus()
    {
        var node = focus.GetValidFocus();
        return node != null && Modal is { } modal && !modal.ContainsNode(node) ? null : node;
    }
    internal void OnFocusChanged() => drag.FocusChanged();
    internal bool IsInputReachable(UiNode node) => UiInputScope.IsReachable(RootNode, node);
    /// <summary>Live view of root-local positions keyed by UiPointerEvent.PointerId.</summary>
    public IReadOnlyDictionary<int, UiPoint> ActiveTouchPositions => captures.ActiveTouchPositions;

    internal UiNode GetTouchCapture(int pointerId)
    {
        if (captures.TryGet((UiPointerKind.Touch, pointerId), out var capture) &&
            capture.Node.InteractionRevision == capture.Revision) return capture.Node;
        return drag.GetTouchSource(pointerId);
    }
    internal bool IsPointerDragScrollPending((UiPointerKind Kind, int Id) pointer) => captures.IsPointerDragScrollPending(pointer);
    internal void ShowTouchSelectionMenu(UiTextInputNode editor) => popups.ShowTouchSelectionMenu(editor);
    internal void UpdatePopups(double now) => popups.UpdatePopups(now);

    internal void Update()
    {
        double now = UiRoot.GetInputTimestampSeconds();
        popups.UpdatePopups(now);
        drag.UpdateDragDrop();
        UpdateNodes(RootNode, now);
        popups.UpdateTextEditMenu();
    }

    private static void UpdateNodes(UiNode node, double now)
    {
        if (!node.Visible || !node.Enabled)
        {
            return;
        }

        if (node is UiPopupLayerNode popup) popup.UpdatePlacement();
        if (node is UiScrollViewNode scrollView)
        {
            scrollView.UpdateScrollPhysics();
        }

        node.UpdateTime(now);

        for (int i = 0; i < node.Children.Count; i++)
        {
            UpdateNodes(node.Children[i], now);
        }
    }

    public bool HandlePointer(UiPointerEvent e)
    {
        var pointer = (e.Kind, e.PointerId);
        captures.TrackTouch(e);
        SetFocusVisible(false);
        if (drag.TrackActiveDragPointer(e) || popups.TrackPopupPointer(e)) return true;
        if (e.Phase == UiPointerPhase.Wheel)
        {
            for (var node = popups.HitTest(e.Position); node != null; node = node.Parent)
            {
                if (DispatchPointer(node, e)) return true;
            }
            return false;
        }

        if (e.Phase == UiPointerPhase.Down) return PointerDown(e);
        if (captures.TryGet(pointer, out var capture))
        {
            if (capture.Revision != capture.Node.InteractionRevision)
            {
                captures.Cancel(pointer, capture, e);
                return true;
            }

            if (drag.TryStartPointerDrag(capture, e)) return true;
            if (e.Phase is not (UiPointerPhase.Up or UiPointerPhase.Cancel))
            {
                if (e.Phase == UiPointerPhase.Move) captures.TryStartPointerDragScroll(e, ref capture);
                return DispatchCaptured(capture, e);
            }

            // Release before callbacks so reentrant cancellation cannot terminate this pointer twice.
            captures.Release(pointer);
            if (e.Kind == UiPointerKind.Touch) captures.UpdateHover(null);
            return DispatchPointer(capture.Node, e);
        }

        var target = popups.HitTest(e.Position);
        if (e.Kind == UiPointerKind.Mouse && e.Phase == UiPointerPhase.Move) captures.UpdateHover(target);
        return target != null && DispatchPointer(target, e);
    }

    private bool PointerDown(UiPointerEvent e)
    {
        UiNode target = popups.HitTestDown(e);
        if (target == null) return false;
        if (popups.BeginPopupPointer(target, e)) return true;

        var capture = captures.Begin(target, e);
        UiNode focusTarget = focus.FindFocusableAncestor(target);
        if (focusTarget?.FocusOnPointerDown == true)
        {
            bool gaining = focusTarget != FocusedNode;
            SetFocus(focusTarget, false);
            if (gaining && FocusedNode == target) e = e with { GainedFocus = true };
        }
        if (!captures.IsCurrent((e.Kind, e.PointerId), capture)) return true;
        drag.BeginDragPress(target, e);
        return DispatchCaptured(capture, e);
    }

    private bool DispatchCaptured(UiPointerCapture.Capture capture, UiPointerEvent e)
    {
        var pointer = (e.Kind, e.PointerId);
        if (!captures.IsCurrent(pointer, capture)) return true;
        capture.Node.NotifyPointerEvent(e);
        if (!captures.IsCurrent(pointer, capture)) return true;
        if (capture.Revision != capture.Node.InteractionRevision)
        {
            captures.Cancel(pointer, capture, e);
            return true;
        }
        return capture.Node.OnPointerEvent(this, e);
    }

    internal bool DispatchPointer(UiNode target, UiPointerEvent e)
    {
        target.NotifyPointerEvent(e);
        return target.OnPointerEvent(this, e);
    }

    public void PointerExited(UiPointerKind kind)
    {
        if (kind == UiPointerKind.Mouse) captures.UpdateHover(null);
    }

    public void CancelAllPointers(UiPointerKind kind)
    {
        if (kind == UiPointerKind.Touch) directTouches?.Clear();
        popups.ResetPopupPointers(kind);
        drag.CancelPointerDrag(kind);
        captures.CancelAll(kind);
    }

    internal void CancelInput()
    {
        drag.Reset();
        popups.CloseTextEditMenu();
        foreach (var kind in BclCompat.GetEnumValues<UiPointerKind>()) CancelAllPointers(kind);
    }

    /// <summary>Runs the control override and activation callback without a preceding press.</summary>
    public bool Activate(UiNode target) => CanDispatchTo(target) && target.Activate(this);

    /// <summary>Invokes a shortcut target without changing focus or simulating a pointer.</summary>
    public bool PressAndActivate(UiNode target) => CanDispatchTo(target) && target.PressAndActivate(this);

    internal bool CanDispatchTo(UiNode target) =>
        IsActiveRoot?.Invoke() != false && IsInputReachable(target) && ActiveScope?.ContainsNode(target) == true;

    /// <summary>Routes from target up to and including scope (the active scope by default).
    /// Unlike HandleCommand this does not move focus or start a drag.</summary>
    public bool RouteCommand(UiNode target, UiCommand command, UiNode? scope = null)
    {
        scope ??= ActiveScope;
        return CanDispatchTo(scope) && UiInputScope.IsReachable(scope, target) &&
            target.RouteCommand(this, command, scope);
    }

    public bool HandleCommand(UiCommand command) => HandleCommand(command, null);

    /// <summary>Restricts both command bubbling and navigation to a reachable part of the active scope.</summary>
    public bool HandleCommand(UiCommand command, UiNode? navigationScope)
    {
        if (IsActiveRoot?.Invoke() == false) return false;
        var target = GetValidFocus();
        var active = ActiveScope;
        if (active == null || navigationScope != null && (!active.ContainsNode(navigationScope) || !IsInputReachable(navigationScope)))
            return false;

        var scope = navigationScope ?? active;
        var modal = Modal;
        SetFocusVisible(true);
        if (scope == active && (drag.HandleDragCommand(command) || popups.HandleCommand(command))) return true;
        if (!scope.ContainsNode(target)) target = null;
        if (target?.RouteCommand(this, command, navigationScope) == true) return true;
        if (modal != Modal || active != ActiveScope || IsActiveRoot?.Invoke() == false) return true;
        return DispatchCommand(command, scope, target) || modal != null;
    }

    private bool DispatchCommand(UiCommand command, UiNode navigationScope, UiNode target)
    {
        switch (command)
        {
            case UiCommand.MoveLeft:
                return focus.MoveFocus(UiDirection.Left, navigationScope);
            case UiCommand.MoveRight:
                return focus.MoveFocus(UiDirection.Right, navigationScope);
            case UiCommand.MoveUp:
                return focus.MoveFocus(UiDirection.Up, navigationScope);
            case UiCommand.MoveDown:
                return focus.MoveFocus(UiDirection.Down, navigationScope);
            case UiCommand.MoveNext:
                return focus.MoveFocus(UiDirection.Next, navigationScope);
            case UiCommand.MovePrevious:
                return focus.MoveFocus(UiDirection.Previous, navigationScope);
            case UiCommand.Activate:
                // OnCommand already offered activation to the focused control exactly once.
                return false;
            default:
                return target == null && navigationScope.RouteCommand(this, command, navigationScope);
        }
    }

    public bool HandleKeyDown(KeyCode key)
    {
        SetFocusVisible(true);
        if (popups.HandleKeyDown(key)) return true;
        return (GetValidFocus() ?? Modal ?? RootNode).RouteKeyDown(this, key);
    }

    public bool HandleKeyUp(KeyCode key)
    {
        SetFocusVisible(true);
        return (GetValidFocus() ?? Modal ?? RootNode).RouteKeyUp(this, key);
    }

    public bool HandleTextInput(TextCharacter character)
    {
        SetFocusVisible(true);
        return (GetValidFocus() ?? Modal ?? RootNode).RouteTextInput(this, character);
    }
}
