using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;

namespace WindEngine.UI.Input;

internal sealed class UiFocusManager(UiInputRouter router)
{
    private int focusRevision;
    private UiNode RootNode => router.RootNode;
    internal UiNode FocusedNode { get; private set; }
    internal bool FocusVisible { get; private set; } = true;
    internal UiNode ActiveScope => UiInputScope.Resolve(router.Page, CanFocus(FocusedNode) ? FocusedNode : null);

    internal UiNode GetValidFocus()
    {
        // Rebuilding a subtree can leave its previous focus in the router.
        if (FocusedNode != null && (FocusedNode.FocusOwner != this || !CanFocus(FocusedNode)))
        {
            SetFocus(null);
        }

        return FocusedNode;
    }

    internal bool CanFocus(UiNode node)
    {
        return node?.Focusable == true && UiInputScope.IsReachable(RootNode, node);
    }

    internal void SetFocus(UiNode node)
    {
        SetFocus(node, true);
    }

    internal void SetFocus(UiNode node, bool bringIntoView)
    {
        if (FocusedNode == node && (node == null || node.FocusOwner == this))
        {
            return;
        }

        // A focus handler may redirect focus. The innermost request owns the remaining notifications.
        int revision = ++focusRevision;
        if (FocusedNode?.FocusOwner == this) FocusedNode.SetFocusOwner(null);
        if (revision != focusRevision) return;
        FocusedNode = null;
        if (CanFocus(node))
        {
            node.FocusOwner?.SetFocus(null);
            if (revision != focusRevision || node.FocusOwner != null) return;
            if (node is UiTextInputNode && router.RequestTextFocus?.Invoke() == false) return;
        }
        if (revision != focusRevision) return;
        FocusedNode = CanFocus(node) ? node : null;
        for (UiNavigationGroup group = FocusedNode?.Navigation.Group; group != null; group = group.Parent)
        {
            group.LastFocusedNode = FocusedNode;
        }

        FocusedNode?.SetFocusOwner(this);
        if (revision != focusRevision) return;
        FocusedNode?.SetFocusVisible(FocusVisible);
        FocusedNode?.RouteDescendantFocused(router, FocusedNode, bringIntoView);
        router.OnFocusChanged();
    }

    internal void SetFocusVisible(bool visible)
    {
        if (FocusVisible == visible)
        {
            return;
        }

        FocusVisible = visible;
        FocusedNode?.SetFocusVisible(visible);
    }

    internal bool FocusDefault()
    {
        return ActiveScope is { } scope && FocusDefault(scope);
    }

    internal bool FocusDefault(UiNode scope)
    {
        UiNode firstFocusable = FindFirstFocusable(scope ?? RootNode);
        if (firstFocusable == null)
        {
            return false;
        }

        SetFocus(firstFocusable);
        return true;
    }

    internal bool MoveFocus(UiDirection direction, UiNode navigationScope)
    {
        UiNode traversalRoot = navigationScope ?? ActiveScope;
        if (traversalRoot == null) return false;
        UiNode explicitTarget = GetExplicitNavigationTarget(direction);
        if (explicitTarget != null && CanFocusWithin(explicitTarget, traversalRoot))
        {
            SetFocus(RestoreNavigationGroupFocus(explicitTarget, traversalRoot));
            return true;
        }

        bool sequential = direction is UiDirection.Next or UiDirection.Previous;
        UiNode target = sequential
            ? FindTabStop(traversalRoot, FocusedNode, direction == UiDirection.Previous)
            : FindSpatialFocus(direction, traversalRoot);
        if (target == null)
        {
            return false;
        }

        SetFocus(sequential ? target : RestoreNavigationGroupFocus(target, traversalRoot));
        return true;
    }

    private UiNode RestoreNavigationGroupFocus(UiNode target, UiNode traversalRoot)
    {
        UiNavigationGroup group = target.Navigation.Group;
        // 从区域外进入时恢复整个区域的落点，区域内部跨行时只恢复目标行。
        while (group?.Parent != null && !group.Parent.Contains(FocusedNode))
        {
            group = group.Parent;
        }

        UiNode remembered = group?.LastFocusedNode;
        // 先由现有导航决定目标组，再恢复组内落点；逐项导航不使用记忆。
        return group != null && !group.Contains(FocusedNode) && group.Contains(remembered) && CanFocusWithin(remembered, traversalRoot) ? remembered : target;
    }

    private UiNode GetExplicitNavigationTarget(UiDirection direction)
    {
        if (FocusedNode == null)
        {
            return null;
        }

        return direction switch
        {
            UiDirection.Left => FocusedNode.Navigation.Left,
            UiDirection.Right => FocusedNode.Navigation.Right,
            UiDirection.Up => FocusedNode.Navigation.Up,
            UiDirection.Down => FocusedNode.Navigation.Down,
            _ => null
        };
    }

    private UiNode FindTabStop(UiNode traversalRoot, UiNode pivot, bool previous)
    {
        // Tree order breaks ties between equal tab indices. Keep the wrap target in the same pass.
        if (!CanFocusWithin(pivot, traversalRoot)) pivot = null;
        bool passedPivot = false;
        UiNode next = null, wrap = null;
        foreach (var node in traversalRoot.EnumerateDepthFirst())
        {
            if (node == pivot) passedPivot = true;
            if (!node.Navigation.IsTabStop || !CanFocus(node)) continue;

            int index = node.Navigation.TabIndex;
            if (wrap == null || (previous ? index >= wrap.Navigation.TabIndex : index < wrap.Navigation.TabIndex))
                wrap = node;

            if (pivot == null || node == pivot) continue;
            int order = index.CompareTo(pivot.Navigation.TabIndex);
            if (order == 0) order = passedPivot ? 1 : -1;
            if ((order < 0) != previous) continue;
            if (next == null || (previous ? index >= next.Navigation.TabIndex : index < next.Navigation.TabIndex))
                next = node;
        }

        return next ?? wrap;
    }

    private UiNode FindSpatialFocus(UiDirection direction, UiNode traversalRoot)
    {
        if (FocusedNode == null)
        {
            return FindFirstFocusable(traversalRoot);
        }

        UiRect currentBounds = FocusedNode.GetAbsoluteBounds();
        UiPoint currentCenter = currentBounds.Center;
        UiNode bestNode = null;
        float bestScore = float.MaxValue;
        foreach (UiNode candidate in traversalRoot.EnumerateDepthFirst())
        {
            if (candidate == FocusedNode || !CanFocus(candidate))
            {
                continue;
            }

            UiPoint candidateCenter = candidate.GetAbsoluteBounds().Center;
            if (!IsInDirection(currentCenter, candidateCenter, direction))
            {
                continue;
            }

            float primaryDistance = GetPrimaryDistance(currentCenter, candidateCenter, direction);
            float crossDistance = GetCrossDistance(currentCenter, candidateCenter, direction);
            float score = (primaryDistance * 1000f) + crossDistance;
            if (score < bestScore)
            {
                bestScore = score;
                bestNode = candidate;
            }
        }

        return bestNode;
    }

    private UiNode FindFirstFocusable(UiNode traversalRoot)
    {
        UiNode defaultFocus = traversalRoot.Navigation.DefaultFocus;
        if (CanFocusWithin(defaultFocus, traversalRoot))
        {
            return defaultFocus;
        }

        return FindTabStop(traversalRoot, null, previous: false);
    }

    internal UiNode FindFocusableAncestor(UiNode node)
    {
        UiNode current = node;
        while (current != null)
        {
            if (CanFocus(current))
            {
                return current;
            }

            current = current.Parent;
        }

        return null;
    }

    private bool CanFocusWithin(UiNode node, UiNode traversalRoot)
    {
        return CanFocus(node) && traversalRoot.ContainsNode(node);
    }

    private static bool IsInDirection(UiPoint from, UiPoint to, UiDirection direction)
    {
        return direction switch
        {
            UiDirection.Left => to.X < from.X,
            UiDirection.Right => to.X > from.X,
            UiDirection.Up => to.Y < from.Y,
            UiDirection.Down => to.Y > from.Y,
            _ => false
        };
    }

    private static float GetPrimaryDistance(UiPoint from, UiPoint to, UiDirection direction)
    {
        return direction switch
        {
            UiDirection.Left => from.X - to.X,
            UiDirection.Right => to.X - from.X,
            UiDirection.Up => from.Y - to.Y,
            UiDirection.Down => to.Y - from.Y,
            _ => 0f
        };
    }

    private static float GetCrossDistance(UiPoint from, UiPoint to, UiDirection direction)
    {
        return direction is UiDirection.Left or UiDirection.Right ? Math.Abs(to.Y - from.Y) : Math.Abs(to.X - from.X);
    }
}
