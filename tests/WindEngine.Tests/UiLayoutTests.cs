using WindEngine.Graphics.Drawing;
using System.Diagnostics;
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
using WindEngine.Fonts;

internal static class UiLayoutTests
{
    private sealed class ResponsiveContent : UiNode
    {
        private readonly UiStackPanelNode stack;

        internal ResponsiveContent()
        {
            Layout = UiLayoutSpec.Fill();
            stack = Add(new UiStackPanelNode { Layout = UiLayoutSpec.Fill() });
        }

        protected override void MeasureChildren(UiSize availableSize)
        {
            stack.Spacing = availableSize.Width / 10;
            base.MeasureChildren(availableSize);
        }
    }

    internal static void AssignedSlots()
    {
        // The stack stretches each panel beyond its measured maximum width.
        foreach (var panel in new UiNode[] { new UiSafeAreaNode(), new UiGridPanelNode { Columns = 1 }, new UiSplitViewNode(), new UiInfoBarNode() })
        {
            var stack = new UiStackPanelNode
            {
                Layout = UiLayoutSpec.Fill(), Orientation = UiOrientation.Vertical,
                HorizontalContentAlignment = UiHorizontalAlignment.Stretch
            };
            panel.Layout.MaxWidth = 120;
            stack.Add(panel);
            UiNode host = panel;
            if (panel is UiSplitViewNode split) host = split.FirstPane;
            if (panel is UiInfoBarNode bar)
            {
                host = bar.ActionButton;
                host.Visible = true;
                host.Layout = UiLayoutSpec.Fill();
            }
            var content = host.Add(new ResponsiveContent());
            var panelRoot = new UiRoot(stack);
            foreach (int width in new[] { 240, 200, 100 })
            {
                panelRoot.UpdateViewport(width, 180);
                Check(content.DesiredSize.Width == content.Bounds.Width && content.Bounds.Width > 0 &&
                    !stack.IsMeasureDirty && !stack.IsArrangeDirty, $"Actual width of {panel.GetType().Name} at {width}");
            }
        }

        var page = new UiNode { Layout = UiLayoutSpec.Fill() };
        var anchor = page.Add(new UiNode { Layout = UiLayoutSpec.Size(20, 20) });
        var layer = page.Add(new UiPopupLayerNode());
        var root = new UiRoot(page);
        root.UpdateViewport(240, 180);
        var popup = new ResponsiveContent();
        layer.Show(root.InputRouter, anchor, popup, new(120, 80));
        root.Update();
        Check(popup.DesiredSize == new UiSize(120, 80), "Popup uses its placed size");

        var toasts = page.Add(new UiToastLayerNode());
        toasts.Show("Status");
        var button = ((UiInfoBarNode)toasts.Children[0]).ActionButton;
        button.Visible = true;
        button.Layout = UiLayoutSpec.Fill();
        var action = button.Add(new ResponsiveContent());
        root.Update();
        Check(action.DesiredSize.Width == action.Bounds.Width, "Toast action uses the notice width");
    }

    internal static void PanelChanges()
    {
        var failures = new List<string>();
        foreach (UiNode panel in new UiNode[] { new UiWrapPanelNode(), new UiStackPanelNode { Orientation = UiOrientation.Horizontal } })
        {
            var a = panel.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(20, 10) });
            var b = panel.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(30, 10) });
            var root = new UiRoot(panel) { AutoUpdateViewportFromScreen = false };
            root.UpdateViewport(120, 40);
            Check(a.Bounds.X == 0 && b.Bounds.X == 20, "Initial positions");
            Check(panel.SetChildIndex(b, 0) && panel.Children[0] == b, "Model order");
            Verify(30);
            b.Layout.Width = 45;
            Verify(45);

            void Verify(float width)
            {
                root.Update();
                if (b.Bounds.X != 0 || b.Bounds.Width != width || a.Bounds.X != width)
                {
                    failures.Add($"{panel.GetType().Name} expected {width}, A.X={a.Bounds.X}, B.X={b.Bounds.X}, B.Width={b.Bounds.Width}");
                    // Keep the two regressions independent, even on an older engine.
                    panel.InvalidateMeasure();
                    root.Update();
                    Check(b.Bounds.X == 0 && b.Bounds.Width == width && a.Bounds.X == width, "Forced layout");
                }
                Check(panel.HitTest(new(1, 1)) == b && panel.HitTest(new(width + 1, 1)) == a, "Hit follows layout");
            }
        }
        Check(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    internal static void SharedConstraints()
    {
        var spec = UiLayoutSpec.Size(10, 10);
        var a = new UiNode { Layout = spec };
        var b = new UiNode { Layout = spec };
        var first = new UiNode { Layout = UiLayoutSpec.Fill() };
        var second = new UiNode { Layout = UiLayoutSpec.Fill() };
        first.Add(a);
        second.Add(b);
        var one = new UiRoot(first);
        var two = new UiRoot(second);
        one.UpdateViewport(100, 40);
        two.UpdateViewport(100, 40);
        spec.Height = 20;
        one.Update();
        two.Update();
        Check(a.Bounds.Height == 20 && b.Bounds.Height == 20, "Shared change reaches both roots");
        spec.Height = 20;
        Check(!first.IsMeasureDirty && !second.IsMeasureDirty, "Same value is inert");
        a.Layout = UiLayoutSpec.Size(5, 5);
        one.Update();
        spec.WithOffset(7, 8);
        Check(!first.IsArrangeDirty && !second.IsMeasureDirty && second.IsArrangeDirty, "Unsubscribe and position only");
        two.Update();
        Check(b.Bounds.X == 7 && b.Bounds.Y == 8, "Fluent changes notify");
        first.Add(b);
        Check(second.Children.Count == 0 && b.Parent == first, "Single parent");
        bool rejected = false;
        try { b.Add(first); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && first.Parent == null && b.Parent == first, "Cycle rejected before detaching");
        first.ClearChildren();
        Check(b.Parent == null && a.Parent == null && first.Children.Count == 0, "Clear detaches all children");
    }

    private sealed class CallbackNode : UiNode
    {
        internal Action Measuring, Arranging;
        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            var value = base.MeasureSelf(availableSize);
            Measuring?.Invoke();
            return value;
        }
        protected override void ArrangeChildren()
        {
            base.ArrangeChildren();
            Arranging?.Invoke();
        }
    }

    internal static void DuringLayout()
    {
        var stack = new UiStackPanelNode { Layout = UiLayoutSpec.Fill() };
        var child = stack.Add(new CallbackNode { Layout = UiLayoutSpec.Size(10, 10) });
        var other = stack.Add(new UiNode { Layout = UiLayoutSpec.Size(5, 5) });
        var root = new UiRoot(stack) { AutoUpdateViewportFromScreen = false };
        child.Measuring = () =>
        {
            child.Layout.Width = 15;
            root.UpdateViewport(90, 30);
        };
        child.Arranging = () => child.Layout.Height = 12;
        root.UpdateViewport(120, 40);
        Check(child.Bounds.Height == 12 && other.Bounds.X == 15 && stack.Bounds.Width == 90 &&
            !stack.IsMeasureDirty && !stack.IsArrangeDirty, "Layout settles mutations and a nested viewport update");
        child.Measuring = () => child.Layout.Width = child.Layout.Width == 15 ? 16 : 15;
        child.InvalidateMeasure();
        bool failed = false;
        try { root.Update(); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed && stack.IsMeasureDirty, "A non-convergent measure is bounded");
        child.Measuring = null;
        root.Update();
        Check(!stack.IsMeasureDirty, "A failed pass is recoverable");

        var safe = new UiSafeAreaNode();
        var looping = safe.Add(new CallbackNode { Layout = UiLayoutSpec.Fill() });
        var safeRoot = new UiRoot(safe);
        int attempts = 0;
        looping.Arranging = () =>
        {
            attempts++;
            looping.Layout.Height = looping.Layout.Height == 10 ? 20 : 10;
        };
        failed = false;
        try { safeRoot.UpdateViewport(120, 40); }
        catch (InvalidOperationException e) when (e.Message.StartsWith("UI layout did not converge", StringComparison.Ordinal))
        {
            failed = true;
        }
        Check(failed && attempts == 16 && safe.IsMeasureDirty, "A genuine arrange/measure cycle still reaches the guard");
        looping.Arranging = null;
        safeRoot.Update();
        Check(!safe.IsMeasureDirty && !safe.IsArrangeDirty, "Correcting the cycle lets the pending work finish");

        var notice = new UiInfoBarNode { Text = "A long message" };
        var noticeRoot = new UiRoot(notice);
        noticeRoot.UpdateViewport(90, 30);
        noticeRoot.UpdateViewport(50, 30);
        Check(notice.Children[0].Layout.MaxWidth == null && !notice.IsMeasureDirty, "Transient constraints stay local");
    }

    private sealed class VariableFont : Font
    {
        public int Advance = 8;
        public override int MetricsVersion => Advance;
        public override int StringWidth(string text) => Advance * text.Length;
        public override void DrawString(DrawingContext g, int x, int y, string text, Color color, FRect clip) { }
    }

    internal static void FontDependencies()
    {
        using var font = new VariableFont();
        var stack = new UiStackPanelNode { Layout = UiLayoutSpec.Fill() };
        var label = stack.Add(new UiLabelNode { Layout = new(), Text = "AB", Font = font });
        var probe = stack.Add(new Probe());
        var root = new UiRoot(stack);
        root.UpdateViewport(100, 30);
        Probe.Measures = 0;
        font.Advance = 11;
        root.Update();
        Check(probe.Bounds.X == 22 && Probe.Measures == 0, "Font metric invalidation is local");
        label.Text = "ABC";
        root.Update();
        Check(probe.Bounds.X == 33, "Content change moves siblings");
        label.Visible = false;
        root.Update();
        Check(probe.Bounds.X == 0, "Hidden children do not occupy stack slots");
        label.Visible = true;
        root.Update();
        Check(probe.Bounds.X == 33, "Showing restores the slot");
        stack.RemoveChild(label);
        root.Update();
        label.Measure(new(100, 30));
        font.Advance = 15;
        root.Update();
        Check(!label.IsMeasureDirty && !stack.IsMeasureDirty, "Detach separates measurement dependencies");
        label.Measure(new(100, 30));
        Check(label.DesiredSize.Width == 45, "A detached node can be measured independently");
    }

    internal static void VirtualRows()
    {
        var list = new UiVirtualListNode { ItemHeight = 20 };
        var root = new UiRoot(list) { AutoUpdateViewportFromScreen = false };
        int binds = 0;
        list.SetItems(200, (row, index) =>
        {
            row.Layout = UiLayoutSpec.Fill();
            row.Text = index.ToString();
            binds++;
        });
        root.UpdateViewport(120, 60);
        int original = binds;
        root.UpdateViewport(90, 60);
        Check(binds == original && list.Children.All(row => row.DesiredSize == new UiSize(90, 20)),
            "Resize measures row slots without rebinding");
        list.ItemHeight = 30;
        root.Update();
        Check(list.Children.Count == 5 && list.Children.All(row => row.DesiredSize == new UiSize(90, 30)),
            "Row height changes update constraints in the recycled pool");
        list.SetItems(10, (row, i) => list.SetItems(2, (r, n) => r.Text = $"new {n}"));
        root.Update();
        Check(list.Children.Count == 2 && ((UiButtonNode)list.Children[1]).Text == "new 1" &&
            !list.IsMeasureDirty, "Reentrant rebinding discards the previous window");
    }

    internal static void Geometry()
    {
        var outer = new UiScrollViewNode { Layout = UiLayoutSpec.Fill(), BounceEnabled = false };
        outer.Add(new UiNode { Layout = UiLayoutSpec.Size(200, 200) });
        var inner = outer.Add(new UiScrollViewNode
        {
            Layout = UiLayoutSpec.Absolute(20, 30, 60, 40), ScalePivot = new(.5f, .5f),
            ScaleX = 1.5f, ScaleY = 2, BounceEnabled = false
        });
        var leaf = inner.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(10, 20, 20, 40) });
        var root = new UiRoot(outer) { AutoUpdateViewportFromScreen = false };
        int hostX = 3;
        root.BindHost(() => new(hostX, 4), null, null, null);
        root.UpdateViewport(7, 8, 120, 100);
        Check(leaf.GetAbsoluteBounds() == new UiRect(20, 50, 30, 80), "Scaled pivot");
        outer.SetScrollOffset(2, 5);
        inner.SetScrollOffset(0, 10);
        var point = leaf.LocalToRoot(new(4, 5));
        Check(point == new UiPoint(24, 35) && leaf.RootToLocal(point) == new UiPoint(4, 5), "Nested scroll and inverse");
        Check(leaf.GetParentTransform().TransformPoint(new(4, 5)) == new UiPoint(14, 15), "Parent viewport");
        Check(outer.HitTest(point) == leaf && outer.HitTest(new(point.X, 86)) != leaf, "Inner viewport clips hit");
        Check(leaf.LocalToScreen(new(4, 5)) == new UiPoint(34, 47) &&
            leaf.ScreenToLocal(34, 47) == new UiPoint(4, 5), "Host and viewport");
        hostX = 12;
        root.Update();
        Check(leaf.LocalToScreen(new(4, 5)) == new UiPoint(43, 47), "Moving the host changes screen coordinates");
        inner.ScaleY = 0;
        Check(leaf.GetAbsoluteBounds().Height == 0 && outer.HitTest(point) != leaf, "Collapsed axis is not hittable");
        inner.ScaleY = 1;
        inner.ScalePivot = UiPoint.Zero;
        inner.Layout.Offset = new(10, 20);
        root.Update();
        Check(leaf.GetAbsoluteBounds().Y == 25, "Geometry refresh after moving or rescaling an ancestor");
    }

    internal static void Incremental()
    {
        var tree = new Probe { Layout = UiLayoutSpec.Fill() };
        var branch = tree.Add(new Probe { Layout = UiLayoutSpec.Size(30, 30) });
        var leaf = branch.Add(new Probe { Layout = UiLayoutSpec.Size(10, 10) });
        tree.Add(new Probe { Layout = UiLayoutSpec.Size(10, 10) }).Add(new Probe());
        var root = new UiRoot(tree);
        root.UpdateViewport(100, 60);
        Probe.Measures = Probe.Arranges = 0;
        tree.Measure(new(100, 60));
        tree.Arrange(new(0, 0, 100, 60));
        Check(Probe.Measures == 0 && Probe.Arranges == 0, "Identical layout reuses all results");
        leaf.Layout.Width = 12;
        root.Update();
        Check(Probe.Measures == 3 && Probe.Arranges == 3 && leaf.Bounds.Width == 12, "Only the edited path runs");
        Probe.Measures = Probe.Arranges = 0;
        leaf.Layout.Offset = new(3, 4);
        root.Update();
        Check(Probe.Measures == 0 && Probe.Arranges == 3 && leaf.Bounds.Y == 4, "Position does not measure");
        Probe.Measures = Probe.Arranges = 0;
        root.UpdateViewport(101, 60);
        Check(Probe.Measures == 3 && Probe.Arranges == 3, "Fixed branches shield grandchildren from viewport changes");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Probe : UiNode
    {
        internal static int Measures, Arranges;
        protected override UiSize MeasureSelf(UiSize availableSize)
        {
            Measures++;
            return base.MeasureSelf(availableSize);
        }
        protected override void ArrangeChildren()
        {
            Arranges++;
            base.ArrangeChildren();
        }
    }

    internal static void Profile()
    {
        var tree = new Probe { Layout = UiLayoutSpec.Fill() };
        for (int i = 0; i < 32; i++)
        {
            var row = tree.Add(new Probe { Layout = UiLayoutSpec.Absolute(0, i * 16, 512, 16) });
            for (int j = 0; j < 32; j++)
                row.Add(new Probe { Layout = UiLayoutSpec.Absolute(j * 16, 0, 16, 16), HitTestMode = UiHitTestMode.Self });
        }
        var leaf = tree.Children[0].Children[0];
        var size = new UiSize(512, 512);
        var rect = new UiRect(0, 0, 512, 512);
        void Layout()
        {
            tree.Measure(size);
            tree.Arrange(rect);
        }
        Layout();
        Sample("repeat", Layout);
        Sample("local", () =>
        {
            leaf.Visible = !leaf.Visible;
            Layout();
        });
        Sample("hit", () => Check(tree.HitTest(new(8, 8)) == leaf, "Hit"));
        Console.WriteLine($"leaf {leaf.GetAbsoluteBounds()} last {tree.Children[31].Children[31].GetAbsoluteBounds()}");

        static void Sample(string name, Action run)
        {
            for (int i = 0; i < 200; i++) run();
            Probe.Measures = Probe.Arranges = 0;
            long start = Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) run();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var elapsed = Stopwatch.GetElapsedTime(start);
            Console.WriteLine($"{name} x1000 {elapsed.TotalMilliseconds:F3} ms {bytes} B measures {Probe.Measures} arranges {Probe.Arranges}");
        }
    }
}
