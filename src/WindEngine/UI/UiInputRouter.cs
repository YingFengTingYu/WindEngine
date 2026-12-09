using System;
using System.Collections.Generic;
using System.Linq;

namespace WindEngine.UI
{
    public sealed partial class UiInputRouter
    {
        private readonly Dictionary<(UiPointerKind Kind, int Id), PendingDragScroll> pendingDragScrolls = new();
        private readonly Dictionary<(UiPointerKind Kind, int Id), (UiNode Node, UiPointerButton Button, int Revision)> pointerCaptures = new();
        private readonly Dictionary<int, UiPoint> activeTouchPositions = new();
        internal IReadOnlyDictionary<int, UiPoint> ActiveTouchPositions => this.activeTouchPositions;

        private bool focusVisible = true;
        private UiNode hoveredNode;
        public UiInputRouter(UiNode rootNode)
        {
            RootNode = rootNode ?? throw new ArgumentNullException(nameof(rootNode));
        }

        public UiNode RootNode { get; }
        public UiNode FocusedNode { get; private set; }
        public UiNode HoveredNode => this.hoveredNode;
        public bool FocusVisible => this.focusVisible;
        public int CapturedPointerCount => this.pointerCaptures.Count;

        internal void Update()
        {
            double now = Now;
            UpdatePopups(now);
            UpdateDragDrop();
            UpdateNodes(RootNode, now);
            UpdateTextEditMenu();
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

        private UiNode HitTestPointer(UiPoint point) => textEditPopup?.HitTest(point) ?? RootNode.HitTest(point);

        public bool HitTestVisibleAt(UiPoint point)
        {
            return HitTestPointer(point) != null;
        }

        public bool HandlePointer(UiPointerEvent e)
        {
            var pointer = (e.Kind, e.PointerId);
            if (e.Kind == UiPointerKind.Touch)
            {
                if (e.Phase == UiPointerPhase.Down || e.Phase == UiPointerPhase.Move && this.activeTouchPositions.ContainsKey(e.PointerId))
                {
                    this.activeTouchPositions[e.PointerId] = e.Position;
                }
                else if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel)
                {
                    this.activeTouchPositions.Remove(e.PointerId);
                }
            }

            SetFocusVisible(false);
            if (TrackActiveDragPointer(e)) return true;
            if (TrackPopupPointer(e)) return true;
            if (e.Phase == UiPointerPhase.Wheel)
            {
                UiNode wheelTarget = HitTestPointer(e.Position);
                return RoutePointerEventToAncestors(wheelTarget, e);
            }

            if (e.Kind == UiPointerKind.Mouse && e.Phase == UiPointerPhase.Move && !this.pointerCaptures.ContainsKey(pointer))
            {
                UpdateHover(HitTestPointer(e.Position));
            }

            if (e.Phase == UiPointerPhase.Down)
            {
                UiNode downTarget = HitTestPointer(e.Position);
                if (textEditPopup is { } popup && (e.Button != UiPointerButton.Primary || downTarget == null || !popup.ContainsNode(downTarget)))
                {
                    CloseTextEditMenu();
                    downTarget = HitTestPointer(e.Position);
                }
                if (downTarget == null)
                {
                    return false;
                }

                if (BeginPopupPointer(downTarget, e)) return true;
                this.pointerCaptures[pointer] = (downTarget, e.Button, downTarget.PointerCaptureRevision);
                PreparePointerDragScroll(downTarget, e);

                UiNode focusTarget = FindFocusableAncestor(downTarget);
                if (focusTarget?.FocusOnPointerDown == true)
                {
                    SetFocus(focusTarget, false);
                }

                BeginDragPress(downTarget, e);
                downTarget.NotifyPointerEvent(e);
                return downTarget.OnPointerEvent(this, e);
            }

            if (this.pointerCaptures.TryGetValue(pointer, out var capture))
            {
                UiNode capturedNode = capture.Node;
                if (capture.Revision != capturedNode.PointerCaptureRevision)
                {
                    this.pointerCaptures.Remove(pointer);
                    this.pendingDragScrolls.Remove(pointer);
                    var cancel = e with { Phase = UiPointerPhase.Cancel, Button = capture.Button };
                    capturedNode.NotifyPointerEvent(cancel);
                    capturedNode.OnPointerEvent(this, cancel);
                    return true;
                }
                if (TryStartPointerDrag(capturedNode, e)) return true;
                if (e.Phase == UiPointerPhase.Move && TryStartPointerDragScroll(e, capturedNode, out UiNode scrollView))
                {
                    capturedNode = scrollView;
                }

                capturedNode.NotifyPointerEvent(e);
                bool handled = capturedNode.OnPointerEvent(this, e);
                if (e.Phase is UiPointerPhase.Up or UiPointerPhase.Cancel)
                {
                    this.pointerCaptures.Remove(pointer);
                    this.pendingDragScrolls.Remove(pointer);
                    if (e.Kind == UiPointerKind.Touch)
                    {
                        UpdateHover(null);
                    }
                }

                return handled;
            }

            UiNode target = HitTestPointer(e.Position);
            if (target == null)
            {
                return false;
            }

            target.NotifyPointerEvent(e);
            return target.OnPointerEvent(this, e);
        }

        private bool RoutePointerEventToAncestors(UiNode target, UiPointerEvent e)
        {
            UiNode current = target;
            while (current != null)
            {
                current.NotifyPointerEvent(e);
                if (current.OnPointerEvent(this, e))
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        public void PointerExited(UiPointerKind kind)
        {
            if (kind == UiPointerKind.Mouse)
            {
                UpdateHover(null);
            }
        }

        public void CancelAllPointers(UiPointerKind kind)
        {
            if (kind == UiPointerKind.Touch)
            {
                this.activeTouchPositions.Clear();
            }

            ResetPopupPointers(kind);
            CancelPointerDrag(kind);
            foreach (var (pointer, capture) in this.pointerCaptures)
            {
                if (pointer.Kind != kind)
                {
                    continue;
                }

                this.pointerCaptures.Remove(pointer);
                this.pendingDragScrolls.Remove(pointer);
                UiPointerEvent cancelEvent = new(kind, pointer.Id, UiPoint.Zero, UiPoint.Zero, capture.Button, UiPointerPhase.Cancel, 0, pointer.Id == 0);
                capture.Node.NotifyPointerEvent(cancelEvent);
                capture.Node.OnPointerEvent(this, cancelEvent);
            }

            PointerExited(kind);
        }

        public bool HandleCommand(UiCommand command)
        {
            return HandleCommand(command, null);
        }

        internal bool HandleCommand(UiCommand command, UiNode navigationScope)
        {
            SetFocusVisible(true);
            if (HandleDragCommand(command)) return true;
            if (command is UiCommand.Back or UiCommand.Cancel && CloseTextEditMenu()) return true;
            if (textEditPopup?.HandleCommand(this, command) == true) return true;
            if (command == UiCommand.ContextMenu && ShowContext(GetValidFocus(), null)) return true;
            if (GetValidFocus()?.RouteCommand(this, command) == true)
            {
                return true;
            }

            switch (command)
            {
                case UiCommand.MoveLeft:
                    return MoveFocus(UiDirection.Left, navigationScope);
                case UiCommand.MoveRight:
                    return MoveFocus(UiDirection.Right, navigationScope);
                case UiCommand.MoveUp:
                    return MoveFocus(UiDirection.Up, navigationScope);
                case UiCommand.MoveDown:
                    return MoveFocus(UiDirection.Down, navigationScope);
                case UiCommand.MoveNext:
                    return MoveFocus(UiDirection.Next, navigationScope);
                case UiCommand.MovePrevious:
                    return MoveFocus(UiDirection.Previous, navigationScope);
                case UiCommand.Activate:
                    return GetValidFocus()?.PressAndActivate(this) == true;
                default:
                    return RootNode.RouteCommand(this, command);
            }
        }

        public bool HandleKeyDown(KeyCode key)
        {
            SetFocusVisible(true);
            if (key == KeyCode.Escape && CloseTextEditMenu()) return true;
            UiCommand? menuCommand = key switch
            {
                KeyCode.Up => UiCommand.MoveUp,
                KeyCode.Down => UiCommand.MoveDown,
                KeyCode.Return => UiCommand.Activate,
                _ => null,
            };
            if (menuCommand is { } action && textEditPopup?.HandleCommand(this, action) == true) return true;
            if ((key == KeyCode.Apps || key == KeyCode.F10 && ServicesShiftDown()) && ShowContext(GetValidFocus(), null)) return true;
            return (GetValidFocus() ?? RootNode).RouteKeyDown(this, key);
        }

        public bool HandleKeyUp(KeyCode key)
        {
            SetFocusVisible(true);
            return (GetValidFocus() ?? RootNode).RouteKeyUp(this, key);
        }

        public bool HandleTextInput(TextCharacter character)
        {
            SetFocusVisible(true);
            return (GetValidFocus() ?? RootNode).RouteTextInput(this, character);
        }

        internal UiNode GetValidFocus()
        {
            // Rebuilding a subtree can leave its previous focus in the router.
            if (FocusedNode != null && (!FocusedNode.IsFocused || !CanFocus(FocusedNode)))
            {
                SetFocus(null);
            }

            return FocusedNode;
        }

        public bool CanFocus(UiNode node)
        {
            return IsFocusable(node) && IsInRootTree(node);
        }

        public void SetFocus(UiNode node)
        {
            SetFocus(node, true);
        }

        public void SetFocus(UiNode node, bool bringIntoView)
        {
            if (FocusedNode == node && (node == null || node.IsFocused))
            {
                return;
            }

            FocusedNode?.SetFocused(false);
            FocusedNode = CanFocus(node) ? node : null;
            for (UiNavigationGroup group = FocusedNode?.Navigation.Group; group != null; group = group.Parent)
            {
                group.LastFocusedNode = FocusedNode;
            }

            FocusedNode?.SetFocused(true);
            FocusedNode?.SetFocusVisible(this.focusVisible);
            FocusedNode?.RouteDescendantFocused(this, FocusedNode, bringIntoView);
            if (dragSession != null && dragPointer == null) UpdateDragDrop();
        }

        public void SetFocusVisible(bool visible)
        {
            if (this.focusVisible == visible)
            {
                return;
            }

            this.focusVisible = visible;
            FocusedNode?.SetFocusVisible(visible);
        }

        public bool FocusDefault()
        {
            return FocusDefault(GetActiveFocusScope() ?? RootNode);
        }

        public bool FocusDefault(UiNode scope)
        {
            UiNode firstFocusable = FindFirstFocusable(scope ?? RootNode);
            if (firstFocusable == null)
            {
                return false;
            }

            SetFocus(firstFocusable);
            return true;
        }

        private bool MoveFocus(UiDirection direction, UiNode navigationScope)
        {
            UiNode traversalRoot = navigationScope ?? GetActiveFocusScope() ?? RootNode;
            UiNode explicitTarget = GetExplicitNavigationTarget(direction);
            if (explicitTarget != null && CanFocusWithin(explicitTarget, traversalRoot))
            {
                SetFocus(RestoreNavigationGroupFocus(explicitTarget, traversalRoot));
                return true;
            }

            UiNode target = direction is UiDirection.Next or UiDirection.Previous ? FindSequentialFocus(direction, traversalRoot) : FindSpatialFocus(direction, traversalRoot);
            if (target == null)
            {
                return false;
            }

            SetFocus(direction is UiDirection.Next or UiDirection.Previous ? target : RestoreNavigationGroupFocus(target, traversalRoot));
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

        private UiNode FindSequentialFocus(UiDirection direction, UiNode traversalRoot)
        {
            List<UiNode> focusableNodes = CollectFocusableNodes(traversalRoot);
            if (focusableNodes.Count == 0)
            {
                return null;
            }

            int currentIndex = FocusedNode == null ? -1 : focusableNodes.IndexOf(FocusedNode);
            int step = direction == UiDirection.Previous ? -1 : 1;
            if (currentIndex < 0 && step < 0)
            {
                currentIndex = 0;
            }

            for (int i = 0; i < focusableNodes.Count; i++)
            {
                currentIndex = (currentIndex + step + focusableNodes.Count) % focusableNodes.Count;
                UiNode candidate = focusableNodes[currentIndex];
                if (candidate.Navigation.IsTabStop)
                {
                    return candidate;
                }
            }

            return null;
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

        private List<UiNode> CollectFocusableNodes(UiNode traversalRoot)
        {
            List<UiNode> focusableNodes = [];
            foreach (UiNode node in traversalRoot.EnumerateDepthFirst())
            {
                if (CanFocus(node))
                {
                    focusableNodes.Add(node);
                }
            }

            // 相同 TabIndex 保持节点树顺序，避免手柄肩键在大菜单中随机跳项。
            return focusableNodes.OrderBy(node => node.Navigation.TabIndex).ToList();
        }

        private UiNode FindFirstFocusable(UiNode traversalRoot)
        {
            UiNode defaultFocus = traversalRoot.Navigation.DefaultFocus;
            if (CanFocusWithin(defaultFocus, traversalRoot))
            {
                return defaultFocus;
            }

            UiNode bestNode = null;
            int bestTabIndex = int.MaxValue;
            foreach (UiNode node in traversalRoot.EnumerateDepthFirst())
            {
                if (CanFocus(node) && node.Navigation.IsTabStop && node.Navigation.TabIndex < bestTabIndex)
                {
                    bestNode = node;
                    bestTabIndex = node.Navigation.TabIndex;
                }
            }

            return bestNode;
        }

        private UiNode FindFocusableAncestor(UiNode node)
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

        private void PreparePointerDragScroll(UiNode target, UiPointerEvent e)
        {
            var pointer = (e.Kind, e.PointerId);
            this.pendingDragScrolls.Remove(pointer);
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

            this.pendingDragScrolls[pointer] = new PendingDragScroll(nearest, e.Position, e.TimestampSeconds, nested);
        }

        internal bool IsPointerDragScrollPending((UiPointerKind Kind, int Id) pointer) => this.pendingDragScrolls.ContainsKey(pointer);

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

        private bool TryStartPointerDragScroll(UiPointerEvent e, UiNode capturedNode, out UiNode scrollTarget)
        {
            scrollTarget = null;
            var pointer = (e.Kind, e.PointerId);
            if (!this.pendingDragScrolls.TryGetValue(pointer, out PendingDragScroll pending)) return false;

            UiScrollViewNode scrollView = pending.Nested
                ? ChooseNestedDragScrollView(pending.ScrollView, pending.StartPosition, e.Position)
                : pending.ScrollView;
            if (scrollView == null || !scrollView.CanStartPointerDragScroll() || !ShouldStartDragScroll(scrollView, pending.StartPosition, e.Position, e.Kind))
            {
                return false;
            }

            this.pendingDragScrolls.Remove(pointer);
            if (capturedNode != scrollView)
            {
                UiPointerEvent cancelEvent = e with { Phase = UiPointerPhase.Cancel, Button = UiPointerButton.Primary };
                capturedNode.NotifyPointerEvent(cancelEvent);
                capturedNode.OnPointerEvent(this, cancelEvent);
            }

            scrollView.BeginPointerDragScroll(pointer, pending.StartPosition, pending.StartTimestampSeconds);
            this.pointerCaptures[pointer] = (scrollView, UiPointerButton.Primary, scrollView.PointerCaptureRevision);
            scrollTarget = scrollView;
            return true;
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

        private UiNode GetActiveFocusScope()
        {
            UiNode current = FocusedNode;
            while (current != null)
            {
                if (current.Navigation.IsFocusScope && current.Navigation.TrapFocus)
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

        private bool IsInRootTree(UiNode node)
        {
            return RootNode.ContainsNode(node);
        }

        private static bool IsFocusable(UiNode node)
        {
            if (node is not { Visible: true, Enabled: true, Focusable: true })
            {
                return false;
            }

            UiNode current = node.Parent;
            while (current != null)
            {
                if (!current.Visible || !current.Enabled)
                {
                    return false;
                }

                current = current.Parent;
            }

            return true;
        }

        private void UpdateHover(UiNode newHoveredNode)
        {
            if (this.hoveredNode == newHoveredNode)
            {
                return;
            }

            this.hoveredNode?.SetHovered(false);
            this.hoveredNode = newHoveredNode;
            this.hoveredNode?.SetHovered(true);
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

        private readonly record struct PendingDragScroll(UiScrollViewNode ScrollView, UiPoint StartPosition, double StartTimestampSeconds, bool Nested);
    }
}
