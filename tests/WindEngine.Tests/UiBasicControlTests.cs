using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

internal static class UiBasicControlTests
{
    internal static void PaintOrder()
    {
        var panel = new UiNode();
        var red = panel.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill(), FillColor = new Color(255, 0, 0), HitTestMode = UiHitTestMode.Self });
        var blue = panel.Add(new UiPanelNode { Layout = UiLayoutSpec.Fill(), FillColor = new Color(0, 0, 255), HitTestMode = UiHitTestMode.Self });
        var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
        root.UpdateViewport(24, 24);
        using var frame = new ControlFrame();
        Verify(blue);
        panel.SetChildIndex(blue, 0);
        root.Update();
        Verify(red);
        blue.ZIndex = 1;
        Check(!panel.IsMeasureDirty && !panel.IsArrangeDirty && panel.IsVisualDirty, "Z order affects only paint and hit testing");
        Verify(blue);
        blue.ZIndex = 0;
        Verify(red);

        void Verify(UiPanelNode top)
        {
            frame.Draw(panel);
            Check(frame.Pixel(8, 8) == top.FillColor.ToInt() && panel.HitTest(new(8, 8)) == top,
                "Top pixel and pointer target agree with stable sibling order");
        }
    }

    internal static void PanelBorderInScrollView()
    {
        var fill = new Color(24, 34, 49);
        var border = new Color(48, 64, 85);
        var scroll = new UiScrollViewNode { Layout = UiLayoutSpec.Fill(), BounceEnabled = false };
        scroll.Add(new UiPanelNode
        {
            Layout = UiLayoutSpec.Size(24, 48),
            FillColor = fill,
            BorderColor = border,
            DrawBorder = true
        });
        var root = new UiRoot(scroll);
        root.UpdateViewport(24, 24);
        scroll.ScrollToBottom();

        using var frame = new ControlFrame();
        frame.Draw(scroll);
        Check(frame.Pixel(12, 23) == border.ToInt() && frame.Pixel(23, 12) == border.ToInt(),
            "The bottom and right borders stay visible at the scroll viewport edges.");
        Check(frame.Pixel(12, 22) == fill.ToInt() && frame.Pixel(22, 12) == fill.ToInt(),
            "The border remains one pixel thick.");
    }

    internal static void NestedScrollWheel()
    {
        var outer = new UiScrollViewNode { InertiaEnabled = false, WheelScrollAmount = 10 };
        outer.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(360, 340) });
        var inner = outer.Add(new UiScrollViewNode
        {
            Layout = UiLayoutSpec.Absolute(20, 20, 100, 90),
            InertiaEnabled = false,
            WheelScrollAmount = 20
        });
        var content = inner.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(300, 290) });
        outer.Add(new UiScrollbarNode { Layout = UiLayoutSpec.Absolute(130, 20, 16, 90), BoundScrollView = inner });
        var root = new UiRoot(outer);
        root.UpdateViewport(160, 140);
        root.MouseMove(50, 45);

        inner.SetScrollOffset(0, 196);
        root.MouseWheel(-120);
        Check(inner.ScrollY == 200 && outer.ScrollY == 0, "The wheel event reaching the edge belongs to the inner view.");
        root.MouseWheel(-120);
        Check(inner.ScrollY == 200 && outer.ScrollY == 10, "The next wheel event at the bottom scrolls the outer view.");
        inner.ScrollChainingEnabled = false;
        root.MouseWheel(-120);
        Check(outer.ScrollY == 10, "Disabling chaining keeps the wheel inside at the boundary.");
        inner.ScrollChainingEnabled = true;
        root.MouseWheel(120);
        Check(inner.ScrollY == 180 && outer.ScrollY == 10, "Reversing the wheel scrolls the inner view again.");
        inner.ScrollToTop();
        root.MouseWheel(120);
        Check(inner.ScrollY == 0 && outer.ScrollY == 0, "The top edge also passes wheel events to the parent.");

        inner.SetScrollOffset(200, 200);
        root.MouseWheel(0, 120);
        Check(inner.ScrollX == 200 && outer.ScrollX == 10, "Horizontal wheel events chain at the right edge.");
        root.MouseWheel(0, -120);
        Check(inner.ScrollX == 180 && outer.ScrollX == 10, "Horizontal reversal stays inside.");
        outer.SetScrollOffset(0, 0);
        root.MouseMove(138, 45);
        root.MouseWheel(-120);
        Check(inner.ScrollY == 200 && outer.ScrollY == 10, "A bound scrollbar passes wheel events at the same edge.");

        root.MouseMove(50, 45);
        content.Layout = UiLayoutSpec.Size(300, 90);
        root.Update();
        root.MouseWheel(-120);
        Check(outer.ScrollY == 20, "An inner view with only horizontal overflow passes vertical wheel events.");
    }

    internal static void NestedWheelInertia()
    {
        var outer = new UiScrollViewNode();
        var middle = outer.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Size(140, 160) });
        middle.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(140, 180) });
        var inner = middle.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Absolute(20, 40, 100, 90) });
        inner.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(100, 290) });
        var root = new UiRoot(outer);
        root.UpdateViewport(160, 140);
        root.MouseMove(50, 45);

        middle.ScrollToBottom();
        inner.ScrollToBottom();
        root.MouseWheel(-120);
        root.Update();
        Check(inner.ScrollY == 200 && middle.ScrollY == 20 && outer.ScrollY > 0,
            "Only the first movable ancestor receives the impulse, even with bounce enabled.");

        outer.ScrollToTop();
        inner.SetScrollOffset(0, 199);
        root.MouseWheel(-120);
        root.Update();
        Check(inner.ScrollY > 200 && outer.ScrollY == 0, "An impulse inside the range can still overshoot.");
        root.MouseWheel(-120);
        root.Update();
        Check(outer.ScrollY > 0, "Outward wheel events chain while the inner view is overscrolled.");

        inner.ScrollToBottom();
        outer.ScrollToBottom();
        root.MouseWheel(-120);
        root.Update();
        Check(inner.ScrollY == 200 && middle.ScrollY == 20 && outer.ScrollY > 20,
            "At the end of the chain only the outermost view bounces.");
    }

    internal static void NestedScrollDragging()
    {
        foreach (UiPointerKind kind in new[] { UiPointerKind.Mouse, UiPointerKind.Touch })
        {
            var outer = new UiScrollViewNode { BounceEnabled = false, InertiaEnabled = false };
            outer.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(190, 360) });
            var inner = outer.Add(new UiScrollViewNode
            {
                Layout = UiLayoutSpec.Absolute(20, 35, 100, 90),
                BounceEnabled = false,
                InertiaEnabled = false
            });
            var content = inner.Add(new UiPanelNode { Layout = UiLayoutSpec.Size(100, 290) });
            var button = inner.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(10, 8, 50, 30) });
            outer.Add(new UiScrollbarNode { Layout = UiLayoutSpec.Absolute(130, 35, 16, 90), BoundScrollView = inner });
            var root = new UiRoot(outer);
            root.UpdateViewport(190, 160);
            var router = root.InputRouter;
            int activations = 0;
            button.Activated = _ => activations++;

            UiPoint previous = default;
            void Pointer(UiPointerPhase phase, UiPoint position)
            {
                router.HandlePointer(new(kind, 0, position, previous, UiPointerButton.Primary, phase, 0, true));
                previous = position;
            }

            void Drag(UiPoint start, UiPoint end)
            {
                Pointer(UiPointerPhase.Down, start);
                Pointer(UiPointerPhase.Move, end);
                Pointer(UiPointerPhase.Up, end);
            }

            Drag(new(95, 90), new(95, 60));
            Check(inner.ScrollY == 30 && outer.ScrollY == 0, $"{kind}: dragging the inner background scrolls the inner view.");

            inner.ScrollToTop();
            Drag(new(45, 70), new(45, 67));
            Drag(new(45, 70), new(45, 52));
            Check(activations == 1 && inner.ScrollY == 18 && outer.ScrollY == 0,
                $"{kind}: a short move still clicks the button and a scroll cancels the click.");

            inner.SetScrollOffset(0, 196);
            Pointer(UiPointerPhase.Down, new(95, 110));
            Pointer(UiPointerPhase.Move, new(95, 80));
            Pointer(UiPointerPhase.Move, new(95, 60));
            Pointer(UiPointerPhase.Up, new(95, 60));
            Check(inner.ScrollY == 200 && outer.ScrollY == 0, $"{kind}: an active drag stays with its view at the edge.");
            Drag(new(95, 90), new(95, 60));
            Check(inner.ScrollY == 200 && outer.ScrollY == 30, $"{kind}: a new drag beyond the inner boundary scrolls the outer view.");
            Drag(new(95, 70), new(95, 90));
            Check(inner.ScrollY == 180 && outer.ScrollY == 30, $"{kind}: reversing from the inner boundary scrolls the inner view.");

            outer.ScrollToTop();
            inner.ScrollToTop();
            Drag(new(138, 42), new(138, 77));
            Check(inner.ScrollY > 0 && outer.ScrollY == 0, $"{kind}: the inner scrollbar keeps its thumb drag.");

            content.Layout = UiLayoutSpec.Size(240, 90);
            outer.Measure(new(190, 160));
            outer.Arrange(new(0, 0, 190, 160));
            Drag(new(95, 90), new(65, 86));
            Drag(new(95, 90), new(87, 60));
            Check(inner.ScrollX == 30 && outer.ScrollY == 30,
                $"{kind}: horizontal drags scroll the inner view and vertical drags scroll the outer view.");
            Check(router.CapturedPointerCount == 0, $"{kind}: releasing the pointer clears its capture.");
        }
    }

    internal static void ControlBordersInsideBounds()
    {
        var border = new Color(226, 192, 100);
        var target = new UiPanelNode { DragDrop = new UiDragDropBehavior { HighlightColor = border } };
        target.SetDropTarget(true);
        (UiNode Control, bool Focused)[] cases =
        [
            (new UiButtonNode { FocusColor = border }, true),
            (new UiToggleNode { BoxSize = 16, Padding = UiThickness.Zero, BorderColor = border }, false),
            (new UiTextInputNode { BorderColor = border }, false),
            (new UiSliderNode { ThumbSize = 16, BorderColor = border }, false),
            (new UiSliderNode { ThumbSize = 16, FocusColor = border, DrawFocusRect = true }, true),
            (new UiScrollbarNode { BorderColor = border }, false),
            (new UiScrollbarNode { FocusColor = border }, true),
            (new UiNineSlicePanelNode { DrawBorder = true, BorderColor = border }, false),
            (target, false)
        ];

        using var frame = new ControlFrame();
        foreach (var (control, focused) in cases)
        {
            var page = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
            control.Layout = UiLayoutSpec.Absolute(4, 5, 16, 16);
            page.Add(control);
            var root = new UiRoot(page);
            root.UpdateViewport(32, 32);
            if (focused)
            {
                root.InputRouter.SetFocus(control);
                root.InputRouter.SetFocusVisible(true);
            }

            frame.Draw(page);
            Check(frame.Pixel(12, 20) == border.ToInt() && frame.Pixel(19, 13) == border.ToInt(),
                $"{control.GetType().Name} draws its border on the last row and column.");
            Check(frame.Pixel(12, 21) == Color.Black.ToInt() && frame.Pixel(20, 13) == Color.Black.ToInt(),
                $"{control.GetType().Name} stops drawing at its bounds.");
        }
    }

    internal static void DataGrid()
    {
        var grid = new UiDataGridNode { RowHeight = 20 };
        UiDataGridColumn[] columns = [
            new ("Rank", i => (i / 2).ToString(), (left, right) => (left / 2).CompareTo(right / 2)),
            new ("Name", i => $"Row {i}", Weight: 2)
        ];
        grid.SetItems(columns, 5000);
        var root = new UiRoot(grid);
        root.UpdateViewport(180, 100);
        var header = grid.Children[0];
        var body = (UiVirtualListNode)grid.Children[1];
        var router = root.InputRouter;
        int activated = -1;
        grid.ItemActivated += (_, sourceIndex) => activated = sourceIndex;
        int selectionEvents = 0;
        grid.SelectionChanged += (_, _) => selectionEvents++;

        void Click(UiPoint point)
        {
            router.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
            router.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, UiPointerPhase.Up, 0, true));
        }

        Check(header.Children[0].Bounds.Width == 60 && body.Children[0].Children[1].Bounds.Left == 60 && body.Children.Count <= 7,
            "Column boundaries agree with the header and only visible rows have cells.");
        Click(new(10, 12));
        Click(new(10, 12));
        Click(new(12, 34));
        Check(grid.SortColumn == 0 && grid.SortDescending && grid.SelectedIndex == 4998 && activated == 4998,
            "Header toggles numeric ordering, stable ties and callbacks use the source index.");
        grid.SelectIndex(1);
        Check(body.ScrollY > 0 && header.Bounds.Top == 0 && grid.SelectedIndex == 1, "Scrolling changes only the body.");
        grid.SortByColumn(0);
        Check(grid.SelectedIndex == 1 && body.SelectedIndex == 1 && selectionEvents == 2,
            "Reordering preserves selection by source row without firing a second change.");
        grid.SetItems(columns, 1);
        Check(grid.SelectedIndex == -1 && selectionEvents == 3, "Replacing data clears a vanished selection exactly once.");
    }

    internal static void TreeView()
    {
        var tree = new UiTreeViewNode { ItemHeight = 20 };
        UiTreeItem[] children = Enumerable.Range(0, 2000).Select(i => new UiTreeItem($"child{i}", $"Item {i}")).ToArray();
        var folder = new UiTreeItem("folder", "Folder", children);
        tree.SetItems([folder, new UiTreeItem("other", "Other")]);
        var root = new UiRoot(tree);
        root.UpdateViewport(180, 80);
        root.FocusDefault();
        var router = root.InputRouter;
        router.HandleCommand(UiCommand.MoveDown);
        Check(tree.SelectedItem == folder && !tree.IsExpanded("folder"), "Direction keys initially select collapsed root rows.");
        router.HandleCommand(UiCommand.MoveRight);
        router.HandleCommand(UiCommand.MoveRight);
        Check(tree.IsExpanded("folder") && tree.SelectedItem == children[0], "Right expands a branch and enters its first child.");
        Check(tree.EnumerateDepthFirst().OfType<UiButtonNode>().Count() <= 7, "Visible hierarchy rows reuse a viewport-sized pool.");
        tree.SelectItem("child1999");
        Check(tree.SelectedItem == children[^1], "Selection scrolls to a distant child by its stable ID.");
        tree.SetExpanded("folder", false);
        Check(tree.SelectedItem == folder, "Collapsing a selected descendant selects the nearest visible ancestor.");
        tree.SelectItem("child100");
        tree.SetItems([new UiTreeItem("other", "Other"), folder]);
        Check(tree.IsExpanded("folder") && tree.SelectedItem == children[100], "Replacing or reordering items retains state by ID.");
        router.HandleCommand(UiCommand.MoveLeft);
        Check(tree.SelectedItem == folder, "Left on a leaf returns to its parent.");
    }

    internal static void SplitView()
    {
        var split = new UiSplitViewNode { FirstMinimumSize = 25, SecondMinimumSize = 30 };
        var child = split.FirstPane.Add(new UiButtonNode { Layout = UiLayoutSpec.Fill() });
        var root = new UiRoot(split);
        root.UpdateViewport(108, 100);
        Check(split.FirstPane.Bounds.Width == 50 && split.SecondPane.Bounds.X == 58 && child.Bounds.Width == 50,
            "Both panes and their children are laid out independently.");
        var router = root.InputRouter;
        void Pointer(UiPointerPhase phase, UiPoint point) =>
            router.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, phase, 0, true));
        Pointer(UiPointerPhase.Down, new(54, 15));
        Pointer(UiPointerPhase.Move, new(98, 15));
        Pointer(UiPointerPhase.Up, new(98, 15));
        root.UpdateViewport(108, 100);
        Check(split.FirstPane.Bounds.Width == 70 && split.SecondPane.Bounds.Width == 30, "Dragging honors the second pane minimum.");
        router.HandleCommand(UiCommand.MoveLeft);
        root.UpdateViewport(108, 100);
        Check(router.FocusedNode == split.Divider && split.FirstPane.Bounds.Width == 58, "A focused divider accepts keyboard and gamepad steps.");
        split.Orientation = UiOrientation.Vertical;
        split.Ratio = 0.75f;
        root.UpdateViewport(50, 20);
        Check(split.FirstPane.Bounds.Height > 0 && split.SecondPane.Bounds.Bottom == 20 && split.Ratio == 0.75f,
            "A narrow viewport shares insufficient space without overwriting the desired ratio.");
        root.UpdateViewport(50, 208);
        Check(split.FirstPane.Bounds.Height == 150 && split.SecondPane.Bounds.Y == 158, "The desired ratio applies again when the viewport grows.");
    }

    internal static void DragDrop()
    {
        var page = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
        var source = page.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(0, 0, 30, 28) });
        var target = page.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(40, 0, 30, 28) });
        var root = new UiRoot(page);
        root.UpdateViewport(80, 32);
        UiInputRouter router = root.InputRouter;
        int clickCount = 0;
        List<UiDropContext> drops = [];
        bool canDrop = true;
        source.Activated = _ => clickCount++;
        source.DragDrop = new UiDragDropBehavior { CreatePayload = () => "inventory item" };
        target.DragDrop = new UiDragDropBehavior { CanDrop = _ => canDrop, Dropped = drops.Add };

        void Pointer(UiPointerKind kind, UiPointerPhase phase, int x) =>
            router.HandlePointer(new(kind, 0, new(x, 12), new(x, 12), UiPointerButton.Primary, phase, 0, true));

        Pointer(UiPointerKind.Mouse, UiPointerPhase.Down, 10);
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Up, 12);
        Check(clickCount == 1, "A short press retains the original click behavior.");
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Down, 10);
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Move, 48);
        Check(target.IsDropTarget, "An eligible destination is highlighted.");
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Up, 50);
        Check(drops.Single() is { Payload: "inventory item", Position: { X: 50 } } && !target.IsDropTarget && clickCount == 1,
            "A drag delivers the current logical position and cancels the source click.");

        Pointer(UiPointerKind.Touch, UiPointerPhase.Down, 10);
        Pointer(UiPointerKind.Touch, UiPointerPhase.Move, 48);
        router.CancelAllPointers(UiPointerKind.Touch);
        Check(!target.IsDropTarget && router.CapturedPointerCount == 0 && drops.Count == 1, "Cancel clears the captured touch and preview.");

        router.SetFocus(source);
        router.HandleCommand(UiCommand.Activate);
        router.HandleCommand(UiCommand.MoveRight);
        Check(target.IsDropTarget, "Directional focus drives the controller preview.");
        canDrop = false;
        router.HandleCommand(UiCommand.Activate);
        Check(drops.Count == 1, "Acceptance is checked again before delivery.");
        canDrop = true;
        router.HandleCommand(UiCommand.Activate);
        Check(drops.Count == 2 && drops[1].Position == null && !target.IsDropTarget, "Controller activation delivers one drop without a pointer.");

        router.SetFocus(source);
        router.HandleCommand(UiCommand.Activate);
        router.SetFocus(target);
        page.RemoveChild(source);
        root.Update();
        Check(!target.IsDropTarget && drops.Count == 2, "Detaching the source clears its preview and prevents delivery.");
    }

    internal static void Toast()
    {
        var page = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
        var button = page.Add(new UiButtonNode { Layout = UiLayoutSpec.Fill() });
        var toasts = page.Add(new UiToastLayerNode());
        var root = new UiRoot(page);
        root.UpdateViewport(200, 100);
        root.InputRouter.SetFocus(button);
        for (int i = 0; i < 4; i++)
        {
            toasts.Show(i.ToString(), duration: TimeSpan.FromSeconds(i + 1));
        }

        toasts.UpdateTime(10);
        root.UpdateViewport(200, 100);
        Check(toasts.Children.Count == 3 && ((UiInfoBarNode)toasts.Children[0]).Text == "1" &&
            toasts.Children[0].Bounds.Bottom < toasts.Children[^1].Bounds.Top, "Recent messages stack inside the available viewport.");
        Check(root.InputRouter.FocusedNode == button && page.HitTest(new(120, 87)) == button,
            "Showing a toast preserves focus and pointer input.");
        toasts.UpdateTime(12);
        Check(toasts.Children.Count == 2, "Only messages whose duration elapsed are removed.");
        page.RemoveChild(toasts);
        Check(toasts.Children.Count == 0, "Detaching the layer clears the page's pending notices.");
    }

    internal static void InfoBar()
    {
        var notice = new UiInfoBarNode { Text = "Could not load", Kind = UiNoticeKind.Error };
        var root = new UiRoot(notice);
        root.UpdateViewport(32, 100);
        Check(notice.GetAccessibilityInfo().Name == "Could not load" && notice.HitTest(new(2, 2)) == null,
            "Status identifies its message and leaves the surface passive.");
        using var frame = new ControlFrame();
        frame.Draw(notice);
        Check(frame.Pixel(1, 3) == new Color(212, 112, 112).ToInt(), "Severity draws an accent on the project panel.");
        notice.ActionButton.Visible = notice.DismissButton.Visible = true;
        int actionCount = 0;
        int dismissCount = 0;
        notice.ActionButton.Activated = _ => actionCount++;
        notice.Dismissed += _ => dismissCount++;
        root.UpdateViewport(32, 100);
        Check(notice.DismissButton.GetAbsoluteBounds().Top >= notice.ActionButton.GetAbsoluteBounds().Bottom,
            "Actions wrap inside a narrow status bar.");
        root.InputRouter.SetFocus(notice.ActionButton);
        root.InputRouter.HandleCommand(UiCommand.Activate);
        root.InputRouter.SetFocus(notice.DismissButton);
        root.InputRouter.HandleCommand(UiCommand.Activate);
        notice.Dismiss();
        Check(actionCount == 1 && dismissCount == 1 && !notice.Visible, "Each activation has one effect.");
    }

    internal static void ProgressBar()
    {
        var track = new Color(24, 30, 38);
        var fill = new Color(92, 162, 208);
        var progress = new UiProgressBarNode { TrackColor = track, FillColor = fill, AccessibleName = "Loading" };
        progress.SetRange(-50, 50);
        progress.Measure(new(24, 32));
        Check(progress.DesiredSize.Width == 24 && progress.DesiredSize.Height == 8, "Horizontal progress measurement.");
        progress.Arrange(new(2, 2, 20, 16));
        Check(progress.HitTest(new(3, 3)) == null && !progress.Focusable, "Progress should leave input to its parent.");
        Check(progress.GetAccessibilityInfo().Role == AccessibilityRole.ProgressBar &&
            progress.GetAccessibilityInfo().Value == 0.5f.ToString("P0"), "Read progress as a localized percentage.");
        using var frame = new ControlFrame();
        frame.Draw(progress);
        Check(frame.Pixel(11, 5) == fill.ToInt() && frame.Pixel(12, 5) == track.ToInt(), "Horizontal fill boundary.");
        progress.Orientation = UiOrientation.Vertical;
        progress.Measure(new(24, 32));
        Check(progress.DesiredSize.Width == 8 && progress.DesiredSize.Height == 32, "Vertical progress measurement.");
        frame.Draw(progress);
        Check(frame.Pixel(8, 9) == track.ToInt() && frame.Pixel(8, 10) == fill.ToInt(), "Vertical fills upwards.");
        progress.Value = 300;
        frame.Draw(progress);
        Check(progress.Value == 50 && frame.Pixel(3, 2) == fill.ToInt(), "Clamp and draw full progress.");
        progress.SetRange(5, 5);
        frame.Draw(progress);
        Check(progress.Value == 5 && frame.Pixel(3, 17) == track.ToInt(), "Empty range draws only its track.");
        progress.IsIndeterminate = true;
        progress.UpdateTime(10);
        frame.Draw(progress);
        Check(frame.Pixel(3, 15) == fill.ToInt() && frame.Pixel(3, 3) == track.ToInt(), "The indefinite segment starts at the bottom.");
        progress.UpdateTime(10.8);
        frame.Draw(progress);
        Check(frame.Pixel(3, 3) == fill.ToInt() && frame.Pixel(3, 15) == track.ToInt() && progress.GetAccessibilityInfo().Value == null,
            "The indefinite segment moves and the control exposes no percentage while loading.");
        progress.IsIndeterminate = false;
        Check(progress.Value == 5 && progress.GetAccessibilityInfo().Value == 0f.ToString("P0"), "Returning to a known duration retains the range and value.");
    }

    internal static void Separator()
    {
        var separator = new UiSeparatorNode { Thickness = 2, LineColor = Color.White };
        separator.Measure(new(24, 20));
        Check(separator.DesiredSize.Width == 24 && separator.DesiredSize.Height == 2, "Horizontal separator measure.");
        separator.Arrange(new(4, 4, 16, 8));
        using var frame = new ControlFrame();
        frame.Draw(separator);
        Check(frame.Pixel(4, 7) == Color.White.ToInt() && frame.Pixel(19, 8) == Color.White.ToInt() &&
            frame.Pixel(4, 6) == Color.Black.ToInt() && frame.Pixel(20, 7) == Color.Black.ToInt(), "Center the line inside its slot.");
        separator.Orientation = UiOrientation.Vertical;
        separator.Measure(new(24, 20));
        Check(separator.DesiredSize.Width == 2 && separator.DesiredSize.Height == 20, "Vertical separator measure.");
        separator.Thickness = 100;
        frame.Draw(separator);
        Check(frame.Pixel(4, 4) == Color.White.ToInt() && frame.Pixel(3, 4) == Color.Black.ToInt() &&
            frame.Pixel(20, 4) == Color.Black.ToInt(), "Clamp an oversized line to the slot.");
        separator.Thickness = 0;
        frame.Draw(separator);
        Check(frame.Pixel(12, 7) == Color.Black.ToInt() && separator.HitTest(new(12, 7)) == null, "Zero thickness and input pass-through.");
    }

    internal static void ProgressRing()
    {
        var ring = new UiProgressRingNode { AccessibleName = "Loading" };
        ring.Measure(new(32, 32));
        Check(ring.DesiredSize == new UiSize(24, 24) && ring.GetAccessibilityInfo() is { Role: AccessibilityRole.ProgressBar, Value: null },
            "The compact ring has an indeterminate progress role.");
        ring.Arrange(new(4, 4, 24, 24));
        using var frame = new ControlFrame();
        var sample = new Point(22, 7);
        ring.UpdateTime(20);
        frame.Draw(ring);
        Check(frame.Pixel(sample.X, sample.Y) == ring.FillColor.ToInt(), "The initial arc uses the progress fill palette.");
        ring.UpdateTime(20.6);
        frame.Draw(ring);
        Check(frame.Pixel(sample.X, sample.Y) == ring.TrackColor.ToInt() && frame.Pixel(16, 16) == Color.Black.ToInt() &&
            ring.HitTest(new(16, 16)) == null, "The arc rotates and the center stays clear and passive.");
    }

    internal static void Expander()
    {
        var panel = new UiExpanderNode { Title = "Details" };
        var child = panel.Content.Add(new UiButtonNode { Text = "Keep me", Layout = UiLayoutSpec.Size(20, 8) });
        int actions = 0;
        child.Activated = _ => actions++;
        List<bool> changes = [];
        panel.ExpandedChanged = (_, expanded) => changes.Add(expanded);
        var root = new UiRoot(panel);
        var router = root.InputRouter;
        void Layout()
        {
            panel.Measure(new(32, 32));
            panel.Arrange(new(0, 0, 32, panel.DesiredSize.Height));
        }
        void Pointer(UiPointerPhase phase, UiPoint point, UiPointerButton button = UiPointerButton.Primary) =>
            router.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, button, phase, 0, true));
        Layout();
        Check(panel.DesiredSize.Height == 32 && panel.HitTest(new(10, 26)) == child, "Expanded content participates in layout and hit testing.");
        Pointer(UiPointerPhase.Down, new(5, 8), UiPointerButton.Secondary);
        Pointer(UiPointerPhase.Up, new(5, 8), UiPointerButton.Secondary);
        Pointer(UiPointerPhase.Down, new(5, 8));
        Pointer(UiPointerPhase.Up, new(5, 8));
        Layout();
        Check(panel.DesiredSize.Height == 24 && !router.CanFocus(child) && panel.HitTest(new(10, 26)) == null &&
            panel.Header.GetAccessibilityInfo() is { Name: "Details", Checked: false }, "Collapsed content leaves layout, hit testing and focus navigation.");
        panel.IsExpanded = false;
        router.SetFocus(panel.Header);
        root.KeyDown(KeyCode.Space);
        Layout();
        Check(panel.Content.Children.Single() == child && child.Text == "Keep me" && router.CanFocus(child), "Reopening keeps child state.");
        Pointer(UiPointerPhase.Down, new(8, 26));
        panel.IsExpanded = false;
        panel.IsExpanded = true;
        Layout();
        Pointer(UiPointerPhase.Up, new(8, 26));
        Check(actions == 0 && router.CapturedPointerCount == 0, "A press on content cannot activate after the panel was closed and reopened.");
        Pointer(UiPointerPhase.Down, new(8, 26));
        Pointer(UiPointerPhase.Up, new(8, 26));
        Check(actions == 1, "The reopened control accepts a fresh press.");
        router.SetFocus(panel.Header);
        Check(router.HandleCommand(UiCommand.Activate) && changes.SequenceEqual([false, true, false, true, false]),
            "Pointer, keyboard, programmatic and controller actions publish one change per transition.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class ControlFrame : IDisposable
    {
        private readonly IGraphicsDriver driver = TestGraphics.Create(new TestHost());
        private readonly TestApp app;
        private readonly DrawingContext graphics;

        public ControlFrame()
        {
            app = new TestApp(driver);
            app.Initialize();
            graphics = app.Render.CreateGraphics();
        }

        public void Draw(UiNode node)
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            node.DrawTree(graphics);
            driver.EndFrame();
            pixels = driver.ReadFrame().ToArray();
        }

        private int[] pixels;
        public uint Pixel(int x, int y) => unchecked((uint)pixels[y * 32 + x]);

        public void Dispose()
        {
            graphics.PrepareForReuse();
            app.Dispose();
            driver.Dispose();
        }
    }
}
