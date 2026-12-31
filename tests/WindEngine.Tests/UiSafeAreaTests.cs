using WindEngine;
using WindEngine.UI.Containers;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;

internal static class UiSafeAreaTests
{
    // Measure in design units, then scale the page into its assigned rectangle.
    private sealed class DesignViewport : UiNode
    {
        internal readonly UiNode Page;
        internal readonly List<UiSize> Constraints = [];

        internal DesignViewport()
        {
            Layout = UiLayoutSpec.Fill();
            Page = Add(new UiNode { Layout = UiLayoutSpec.Fill() });
        }

        protected override void MeasureChildren(UiSize availableSize)
        {
            Constraints.Add(availableSize);
            float scale = Math.Min(availableSize.Width / 640, availableSize.Height / 1136);
            Page.Measure(scale > 0 ? new(availableSize.Width / scale, availableSize.Height / scale) : UiSize.Zero);
        }

        protected override void ArrangeChildren()
        {
            float scale = Math.Min(Bounds.Width / 640, Bounds.Height / 1136);
            Page.ScaleX = Page.ScaleY = scale;
            Page.Arrange(scale > 0 ? new(0, 0, Bounds.Width / scale, Bounds.Height / scale) : UiRect.Empty);
        }
    }

    private sealed class Menu : UiNode
    {
        internal readonly UiStackPanelNode Stack;
        internal readonly UiGridPanelNode Grid;

        internal Menu()
        {
            Layout = UiLayoutSpec.Stretch(47, 125, 47, 146);
            Stack = Add(new UiStackPanelNode { Layout = UiLayoutSpec.Fill(), Orientation = UiOrientation.Vertical });
            Stack.Add(new UiNode { Layout = UiLayoutSpec.Size(540, 204) });
            Grid = Stack.Add(new UiGridPanelNode { MinimumColumnWidth = 267, ColumnSpacing = 12 });
            for (int i = 0; i < 6; i++) Grid.Add(new UiNode { Layout = UiLayoutSpec.Size(267, 205) });
        }

        protected override void MeasureChildren(UiSize availableSize)
        {
            float extra = Math.Max(0, availableSize.Height + Layout.Margin.Vertical - 1136);
            Stack.Spacing = Grid.RowSpacing = extra / 5;
            base.MeasureChildren(availableSize);
        }
    }

    internal static void ResponsiveMenu()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        var phone = new UiThickness(0, 72, 0, 48);
        app.Resize(1080, 2400, 1080, 2400, phone);
        var layer = new UiNode { Layout = UiLayoutSpec.Fill() };
        var safe = layer.Add(new UiSafeAreaNode());
        var viewport = safe.Add(new DesignViewport());
        using var handle = app.UI.AddRoot(new UiRoot(layer) { UpdateWithManager = true });
        var menu = viewport.Page.Add(new Menu());
        Verify(new(0, 72, 1080, 2280));
        viewport.Page.RemoveChild(menu);
        app.UI.Update();
        viewport.Constraints.Clear();
        menu = viewport.Page.Add(new Menu());
        Verify(new(0, 72, 1080, 2280));
        app.Resize(1080, 1920, 1080, 1920);
        Verify(new(0, 72, 1080, 1800));
        app.Resize(1080, 2340, 1080, 2340);
        Verify(new(0, 72, 1080, 2220));
        app.SetSafeAreaInsets(new(0, 96, 0, 24));
        Verify(new(0, 96, 1080, 2220));
        app.SetSafeAreaInsets(new(0, 96, 0, 0));
        Verify(new(0, 96, 1080, 2244));
        app.SetSafeAreaInsets(UiThickness.Zero);
        Verify(new(0, 0, 1080, 2340));
        app.Resize(2400, 1080, 2400, 1080, new(72, 0, 48, 0));
        Verify(new(72, 0, 2280, 1080));
        app.Resize(1536, 2048, 1536, 2048, UiThickness.Zero);
        Verify(new(0, 0, 1536, 2048));

        void Verify(UiRect expected)
        {
            app.UI.Update();
            Check(safe.ContentBounds == expected && viewport.Bounds == expected, $"Expected {expected}, got {safe.ContentBounds}");
            var size = new UiSize(expected.Width, expected.Height);
            Check(viewport.DesiredSize == size && viewport.Constraints.Count > 0 && viewport.Constraints.All(c => c == size),
                "Only the inset constraint reaches the page");
            float gap = Math.Max(0, expected.Height * 640 / expected.Width - 1136) / 5;
            Check(Math.Abs(menu.Stack.Spacing - gap) < .001f && menu.Grid.RowSpacing == menu.Stack.Spacing, "Design-space row spacing");
            Check(layer.EnumerateDepthFirst().All(n => !n.IsMeasureDirty && !n.IsArrangeDirty), "The entire menu settled");
            viewport.Constraints.Clear();
            app.UI.Update();
            Check(viewport.Constraints.Count == 0, "Idle frames reuse the measured page");
        }
    }

    internal static void AndroidCornerRotation()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        var safe = new UiSafeAreaNode();
        var viewport = safe.Add(new DesignViewport());
        var menu = viewport.Page.Add(new Menu());
        using var handle = app.UI.AddRoot(new UiRoot(safe) { UpdateWithManager = true });

        // The drawable is twice the logical size. Half-turns replace only the
        // insets, without any surface resize or change to the logical viewport.
        app.Resize(1080, 2400, 540, 1200, AndroidSafeAreaTests.PhoneInsets(0, 1080, 2400, 72, 60, 35, 48));
        Verify(new(0, 36, 540, 1140));
        app.SetSafeAreaInsets(AndroidSafeAreaTests.PhoneInsets(2, 1080, 2400, 35, 48, 72, 60));
        Verify(new(0, 24, 540, 1140));
        app.Resize(2400, 1080, 1200, 540, AndroidSafeAreaTests.PhoneInsets(1, 2400, 1080, 60, 35, 48, 72));
        Verify(new(36, 0, 1140, 540));
        app.SetSafeAreaInsets(AndroidSafeAreaTests.PhoneInsets(3, 2400, 1080, 48, 72, 60, 35));
        Verify(new(24, 0, 1140, 540));
        app.Resize(1080, 2400, 540, 1200, UiThickness.Zero);
        Verify(new(0, 0, 540, 1200));

        void Verify(UiRect expected)
        {
            app.UI.Update();
            Check(app.SafeAreaBounds == expected && safe.ContentBounds == expected && viewport.Bounds == expected,
                $"Expected {expected}, got {viewport.Bounds}");
            float gap = Math.Max(0, expected.Height * 640 / expected.Width - 1136) / 5;
            Check(Math.Abs(menu.Stack.Spacing - gap) < .001f && menu.Grid.RowSpacing == menu.Stack.Spacing &&
                !safe.IsMeasureDirty && !safe.IsArrangeDirty, "Menu layout settles after rotating the display");
        }
    }

    internal static void NestedTransforms()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        app.Resize(400, 800, 400, 800, new(20, 60, 40, 20));
        var layer = new UiNode { Layout = UiLayoutSpec.Fill() };
        var scaled = layer.Add(new UiNode
        {
            Layout = UiLayoutSpec.Absolute(110, 220, 200, 400),
            ScalePivot = new(.5f, .5f), ScaleX = 2, ScaleY = 2
        });
        var outer = scaled.Add(new UiSafeAreaNode { IgnoredEdges = UiSafeAreaEdges.Top });
        var inner = outer.Add(new UiSafeAreaNode());
        var viewport = inner.Add(new DesignViewport());
        viewport.Page.Add(new Menu());
        using var handle = app.UI.AddRoot(new UiRoot(layer) { AutoUpdateViewportFromScreen = false });
        int hostX = 0;
        handle.Root.BindHost(() => new(hostX, 0), null, null, null);
        layer.Measure(new(400, 800));
        Check(viewport.DesiredSize == new UiSize(170, 360), "Nested insets and pivots are resolved before arrangement");
        handle.Root.UpdateViewport(400, 800);
        Check(outer.ContentBounds == new UiRect(5, 0, 170, 380), "Outer node ignores the top inset");
        Check(inner.ContentBounds == new UiRect(0, 20, 170, 360), "Inner node applies just the remaining inset");
        Check(viewport.Constraints.All(c => c == new UiSize(170, 360)), "Nested measurement never deducts the same inset twice");
        inner.IgnoredEdges = UiSafeAreaEdges.All;
        Verify(new(0, 0, 170, 380));
        outer.IgnoredEdges = UiSafeAreaEdges.None;
        Verify(new(0, 0, 170, 360));
        hostX = 30;
        Verify(new(0, 0, 160, 360));
        scaled.Layout.Offset = new(130, 220);
        Verify(new(0, 0, 150, 360));
        scaled.ScaleY = 0;
        Verify(UiRect.Empty);
        scaled.ScaleY = 1;
        Verify(new(0, 0, 150, 400));

        void Verify(UiRect expected)
        {
            handle.Root.Update();
            Check(inner.ContentBounds == expected && viewport.Bounds == expected &&
                viewport.DesiredSize == new UiSize(expected.Width, expected.Height), $"Expected {expected}, got {inner.ContentBounds}");
        }
    }

    internal static void ScrolledContent()
    {
        using var app = new TestApp(new HeadlessGraphicsDriver(new TestHost()));
        app.Resize(400, 800, 400, 800, new(20, 60, 40, 20));
        var scroll = new UiScrollViewNode { Layout = UiLayoutSpec.Fill() };
        scroll.Add(new UiNode { Layout = UiLayoutSpec.Size(400, 1000) });
        var safe = scroll.Add(new UiSafeAreaNode());
        var viewport = safe.Add(new DesignViewport());
        viewport.Page.Add(new Menu());
        using var handle = app.UI.AddRoot(scroll);
        handle.Root.Update();
        Check(viewport.Bounds == new UiRect(20, 60, 340, 720), "Initial scroll position");
        scroll.SetScrollOffset(0, 100);
        handle.Root.Update();
        Check(viewport.Bounds == new UiRect(20, 160, 340, 640) && viewport.DesiredSize == new UiSize(340, 640),
            $"Scroll changes the safe rectangle in local coordinates, got {viewport.Bounds}");

        // A stack assigns the final origin during arrangement. The page must
        // settle there even though its first constraint omitted that origin.
        var stack = new UiStackPanelNode { Layout = UiLayoutSpec.Fill(), Padding = new(20) };
        stack.Add(safe);
        using var moved = app.UI.AddRoot(stack);
        moved.Root.Update();
        Check(safe.Bounds == new UiRect(20, 20, 360, 760) && viewport.Bounds == new UiRect(0, 40, 340, 720) &&
            viewport.DesiredSize == new UiSize(340, 720), "Reparenting into a padded stack uses the assigned slot");
        scroll.SetScrollOffset(0, 0);
        Check(!stack.IsArrangeDirty, "The previous tree no longer tracks the safe area");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
