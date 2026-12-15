using WindEngine.Input;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input;

internal sealed class UiPointerRouter(IReadOnlyList<UiRoot> roots, UiServices services, UiRootFocus focus, Action notifyPointer)
{
    private readonly UiTouchContacts touchCaptures = new();
    private UiRoot hoverRoot;
    private int capturedMouseButton;
    private UiRoot mouseCapture;

    internal bool HasTouchCapture(long touchId) => touchCaptures.Contains(touchId);

    internal bool TryGetTouch(long touchId, out UiTouchState state)
    {
        state = default;
        if (!touchCaptures.TryGet(touchId, out var contact)) return false;
        var router = contact.Root?.InputRouter;
        UiPoint? position = router != null && router.ActiveTouchPositions.TryGetValue(contact.PointerId, out var point)
            ? point : null;
        state = new(touchId, contact.PointerId, contact.IsPrimary, contact.Root,
            router?.GetTouchCapture(contact.PointerId), contact.Position, position);
        return true;
    }

    internal void LeaveUnless(UiRoot root)
    {
        if (hoverRoot == root) return;
        UiRoot previous = hoverRoot;
        hoverRoot = null;
        previous?.MouseLeave();
    }

    internal void CancelMouseInput()
    {
        UiRoot captured = mouseCapture;
        mouseCapture = null;
        LeaveUnless(null);
        captured?.InputRouter.CancelAllPointers(UiPointerKind.Mouse);
    }

    internal void Clear()
    {
        mouseCapture = null;
        touchCaptures.Clear();
        LeaveUnless(null);
    }

    internal void Detach(UiRoot root)
    {
        if (mouseCapture == root) mouseCapture = null;
        if (hoverRoot == root) hoverRoot = null;
        touchCaptures.Detach(root);
    }

    internal bool HandleMouseDown(float x, float y, int clickCount, bool? inside = null)
    {
        notifyPointer();
        if (mouseCapture != null)
        {
            return false;
        }

        if (!TryGetRootAt(x, y, inside, out UiRoot root, out float localX, out float localY, out var target))
        {
            return false;
        }

        if (root == null)
        {
            return true;
        }

        mouseCapture = root;
        capturedMouseButton = ButtonNumber(clickCount);
        focus.Select(root, target);
        LeaveUnless(root);
        if (mouseCapture != root) return true;
        hoverRoot = root;
        root.MouseDown(localX, localY, capturedMouseButton, ButtonClicks(clickCount));
        return true;
    }

    internal bool HandleMouseMove(float x, float y, bool? inside = null)
    {
        notifyPointer();
        if (mouseCapture != null)
        {
            UiPoint position = GetRootPointerOrigin(mouseCapture);
            mouseCapture.MouseMove(x - position.X, y - position.Y);
            return true;
        }

        bool hit = TryGetRootAt(x, y, inside, out UiRoot root, out float localX, out float localY);
        LeaveUnless(root);
        if (root != null && !focus.IsRegistered(root)) return hit;
        hoverRoot = root;
        root?.MouseMove(localX, localY);
        return hit;
    }

    internal bool HandleMouseUp(float x, float y, int clickCount, bool? inside = null)
    {
        notifyPointer();
        if (mouseCapture == null)
        {
            return TryGetRootAt(x, y, inside, out UiRoot targetRoot, out _, out _) && (targetRoot == null || targetRoot.BlocksPointerInput);
        }

        if (ButtonNumber(clickCount) != capturedMouseButton)
        {
            return false;
        }

        UiRoot root = mouseCapture;
        mouseCapture = null;
        UiPoint position = GetRootPointerOrigin(root);
        root.MouseUp(x - position.X, y - position.Y, capturedMouseButton, ButtonClicks(clickCount));
        return true;
    }

    internal bool HandleMouseWheel(int delta, int horizontalDelta, float x, float y, bool? inside = null)
    {
        notifyPointer();
        if (!TryGetRootAt(x, y, inside, out UiRoot root, out float localX, out float localY))
        {
            return false;
        }

        if (root == null)
        {
            return true;
        }

        root.MouseWheelAt(delta, horizontalDelta, localX, localY);
        return true;
    }

    internal bool HandleTouchBegan(Touch touch, bool? inside = null)
    {
        notifyPointer();
        if (touchCaptures.Contains(touch.IdEnt)) return true;
        float x = (float)touch.Location.X, y = (float)touch.Location.Y;
        if (!TryGetRootAt(x, y, inside, out UiRoot root, out _, out _, out var target))
        {
            return false;
        }

        // A blocked hit still consumes the matching move/up without forwarding it.
        var contact = touchCaptures.Begin(touch.IdEnt, root, new(x, y));
        if (root == null) return true;

        focus.Select(root, target);
        if (touchCaptures.TryGet(touch.IdEnt, out var owner) && owner.Sequence == contact.Sequence)
            root.DispatchTouch(ToRootTouch(touch, root), UiPointerPhase.Down, contact);
        return true;
    }

    internal bool HandleTouchMoved(Touch touch)
    {
        notifyPointer();
        if (!touchCaptures.Move(touch.IdEnt, new((float)touch.Location.X, (float)touch.Location.Y), out var contact)) return false;
        contact.Root?.DispatchTouch(ToRootTouch(touch, contact.Root), UiPointerPhase.Move, contact);
        return true;
    }

    internal bool HandleTouchEnded(Touch touch)
    {
        notifyPointer();
        return FinishTouch(touch, UiPointerPhase.Up);
    }

    internal void HandleTouchCanceled(Touch touch) => FinishTouch(touch, UiPointerPhase.Cancel);

    private bool FinishTouch(Touch touch, UiPointerPhase phase)
    {
        if (!touchCaptures.End(touch.IdEnt, out var contact)) return false;
        contact.Root?.DispatchTouch(ToRootTouch(touch, contact.Root), phase, contact);
        return true;
    }

    internal void HandleTouchesCanceled() => touchCaptures.CancelAll();

    internal UiNode HitTest(float x, float y)
    {
        TryGetRootAt(x, y, true, out _, out _, out _, out var target);
        return target;
    }

    private bool TryGetRootAt(float x, float y, bool? inside, out UiRoot root, out float localX, out float localY)
        => TryGetRootAt(x, y, inside, out root, out localX, out localY, out _);

    private bool TryGetRootAt(float x, float y, bool? inside, out UiRoot root, out float localX, out float localY, out UiNode target)
    {
        target = null;
        if (!(inside ?? (!services.Viewport.HasBars || services.Viewport.LogicalBounds.Contains(x, y))))
        {
            root = null;
            localX = localY = 0;
            return false;
        }

        for (int i = roots.Count - 1; i >= 0; i--)
        {
            if (i >= roots.Count) continue;
            UiRoot candidate = roots[i];
            if (!candidate.IsVisible || candidate.IsDisabled || !candidate.IsMouseVisible)
            {
                continue;
            }

            UiPoint position = GetRootPointerOrigin(candidate);
            float candidateX = x - position.X;
            float candidateY = y - position.Y;
            var hit = candidate.HitTest(candidateX, candidateY);
            if (!focus.IsRegistered(candidate)) continue;
            if (hit == null)
            {
                if (candidate.BlocksPointerInput)
                {
                    root = null;
                    localX = 0;
                    localY = 0;
                    return true;
                }

                continue;
            }

            target = hit;
            root = candidate;
            localX = candidateX;
            localY = candidateY;
            return true;
        }

        root = null;
        localX = 0;
        localY = 0;
        return false;
    }

    private static int ButtonNumber(int clickCount) => clickCount == 3 ? 2 : clickCount < 0 ? 1 : 0;
    private static int ButtonClicks(int clickCount) => clickCount == 3 ? 1 : Math.Abs(clickCount);

    private static UiPoint GetRootPointerOrigin(UiRoot root)
    {
        FPoint position = root.GetAbsPos();
        return new UiPoint((float)position.X, (float)position.Y);
    }

    private static Touch ToRootTouch(Touch touch, UiRoot root)
    {
        Touch localTouch = touch;
        FPoint rootPosition = root.GetAbsPos();
        localTouch.Location -= rootPosition;
        localTouch.PreviousLocation -= rootPosition;
        return localTouch;
    }
}
