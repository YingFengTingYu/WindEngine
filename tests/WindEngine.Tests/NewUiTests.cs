using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.Text.Layout;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

internal static class NewUiTests
{
    internal static void ComboBox()
    {
        var page = new UiPanelNode { Layout = UiLayoutSpec.Size(160, 120) };
        var box = page.Add(new UiComboBoxNode { Layout = UiLayoutSpec.Absolute(100, 90, 60, 24) });
        var layer = page.Add(new UiPopupLayerNode());
        box.SetItems(["First", "Second", "Third"], 1);
        page.Measure(new(160, 120));
        page.Arrange(new(0, 0, 160, 120));
        var root = new UiRoot(page);
        var router = root.InputRouter;
        router.SetFocus(box);
        int changes = 0;
        box.SelectionChanged += (_, _) => changes++;
        root.KeyDown(KeyCode.Space);
        var menu = (UiListNode)layer.TopModal;
        Check(menu.Bounds.Bottom == 90 && menu.Bounds.Right <= 160 && router.FocusedNode == menu.Items[1], "Place above the anchor and focus the selected option.");
        router.HandleCommand(UiCommand.MoveDown);
        router.HandleCommand(UiCommand.Cancel);
        Check(box.SelectedIndex == 1 && changes == 0 && !box.IsOpen && router.FocusedNode == box, "Cancel preserves value and restores focus.");
        box.Open(router);
        router.HandleCommand(UiCommand.MoveDown);
        router.HandleCommand(UiCommand.Activate);
        Check(box.SelectedIndex == 2 && changes == 1 && !box.IsOpen, "Commit once.");
        box.Open(router);
        router.HandlePointer(new(UiPointerKind.Touch, 3, new(2,2), new(2,2), UiPointerButton.Primary, UiPointerPhase.Down, 0, true));
        Check(!box.IsOpen && changes == 1, "An outside press dismisses the list.");
        box.Open(router);
        page.RemoveChild(box);
        Check(!layer.HasModal, "Removing an open anchor closes the popup.");
    }

    internal static void Tabs()
    {
        var tabs = new UiTabViewNode();
        var inventory = new UiScrollViewNode { BounceEnabled = false };
        var a = inventory.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(0, 0, 40, 24) });
        var b = inventory.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(0, 300, 40, 24) });
        var settings = new UiPanelNode();
        var option = settings.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(40, 24) });
        var header = tabs.AddTab("Inventory", inventory);
        tabs.AddTab("Settings", settings);
        var router = new UiInputRouter(tabs);
        tabs.Measure(new(160, 120));
        tabs.Arrange(new(0, 0, 160, 120));
        inventory.SetScrollOffset(0, 100);
        router.SetFocus(b, false);
        router.HandleCommand(UiCommand.NextTab);
        Check(tabs.SelectedPage == settings && router.FocusedNode == option && !router.CanFocus(a), "Switch shoulder focus to the active page.");
        router.HandleCommand(UiCommand.PreviousTab);
        Check(router.FocusedNode == b && inventory.ScrollY == 100, "Restore page focus and scroll position.");
        router.SetFocus(header);
        router.HandleCommand(UiCommand.MoveRight);
        Check(tabs.SelectedIndex == 1 && tabs.SelectedPage == settings && router.FocusedNode != option, "Arrow keys navigate the header strip.");
    }
    internal static void FlowLayout()
    {
        var grid = new UiGridPanelNode { MinimumColumnWidth = 40, ColumnSpacing = 4, RowSpacing = 3, Padding = new(2) };
        var row = Enumerable.Range(0, 4).Select(i => grid.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(20, 10 + i) })).ToArray();
        row[1].Visible = false;
        grid.Measure(new(100, 120)); grid.Arrange(new(0, 0, 100, grid.DesiredSize.Height));
        Check(row[0].Bounds == new UiRect(2, 2, 46, 10) && row[2].Bounds.X == 52 && row[3].Bounds.Y == 17 && grid.DesiredSize.Height == 32, "Grid columns, hidden children and tallest row.");
        grid.Measure(new(45, 120)); grid.Arrange(new(0,0,45,grid.DesiredSize.Height));
        Check(row[3].Bounds.Y == 30, "Narrow grid reflows to a single column.");
        var wrap = new UiWrapPanelNode { ColumnSpacing = 5, RowSpacing = 2 };
        var tags = new[] { 25, 20, 40 }.Select(w => wrap.Add(new UiButtonNode { Layout = UiLayoutSpec.Size(w, 10) })).ToArray();
        wrap.Measure(new(50,80)); wrap.Arrange(new(0,0,50,wrap.DesiredSize.Height));
        Check(tags[1].Bounds.X == 30 && tags[2].Bounds.Y == 12 && wrap.DesiredSize.Height == 22, "Exact fit and wrapped row.");
    }
    internal static void VirtualList()
    {
        var list = new UiVirtualListNode { ItemHeight = 20 };
        int binds = 0, activations = 0;
        list.SetItems(10000, (row, i) => { row.Text = $"Row {i}"; binds++; });
        list.Measure(new(120, 60)); list.Arrange(new(0,0,120,60));
        var router = new UiInputRouter(list);
        var pool = list.Children.ToArray();
        Check(pool.Length <= 6 && list.ContentSize.Height == 200000, "Only visible and buffered rows are realized.");
        list.ItemActivated += (_, _) => activations++;
        var point = new UiPoint(10,10);
        void Pointer(UiPointerPhase phase) => router.HandlePointer(new(UiPointerKind.Touch, 1, point, point, UiPointerButton.Primary, phase, 0, true));
        Pointer(UiPointerPhase.Down);
        list.SetScrollOffset(0, 80000);
        Pointer(UiPointerPhase.Up);
        Check(activations == 0 && list.Children.SequenceEqual(pool) && binds < 20, "Scrolling recycles a bounded pool and cancels stale presses.");
        Pointer(UiPointerPhase.Down); Pointer(UiPointerPhase.Up);
        Check(list.SelectedIndex == 4000 && activations == 1 && router.FocusedNode == list, "Tap binds the new logical index.");
        router.HandleCommand(UiCommand.PageDown);
        Check(list.SelectedIndex == 4003 && list.ScrollY > 80000, "Paging scrolls the logical selection into view.");
        list.SetItems(2, (row,i) => row.Text = i.ToString());
        Check(list.SelectedIndex == -1 && list.ScrollY == 0 && list.Children.Count == 2, "Shrinking the source clamps the viewport.");
    }
    internal static void PopupActions()
    {
        var page = new UiPanelNode { Layout = UiLayoutSpec.Size(240, 160) };
        var target = page.Add(new UiButtonNode { Layout = UiLayoutSpec.Absolute(8, 12, 76, 26) });
        var layer = page.Add(new UiPopupLayerNode());
        target.ToolTip = new UiToolTipNode { Text = "Details", Layout = UiLayoutSpec.Size(80, 20) };
        target.ContextMenu = new UiContextMenu();
        int primary = 0, actions = 0;
        target.Activated = _ => primary++;
        target.ContextMenu.AddItem("Unavailable", _ => throw new Exception(), () => false);
        target.ContextMenu.AddItem("Equip", ctx => { Check(ctx.Node == target, "Command receives owner."); actions++; });
        page.Measure(new(240,160)); page.Arrange(new(0,0,240,160));
        var input = new UiInputRouter(page) { ToolTipDelaySeconds = 0, LongPressSeconds = 0 };
        void Pointer(UiPointerKind kind, UiPointerPhase phase, UiPointerButton button, float x = 20) =>
            input.HandlePointer(new(kind, 1, new(x,20), new(x,20), button, phase, 0, true));
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Move, UiPointerButton.None);
        input.Update();
        Check(layer.VisibleToolTip == target.ToolTip && page.HitTest(new(20,20)) == target, "Tooltip is passive.");
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Down, UiPointerButton.Secondary);
        Pointer(UiPointerKind.Mouse, UiPointerPhase.Up, UiPointerButton.Secondary);
        Check(layer.HasModal && layer.VisibleToolTip == null && primary == 0, "Secondary click opens only the context menu.");
        input.HandleCommand(UiCommand.Activate);
        Check(actions == 1 && input.FocusedNode == target && !layer.HasModal, "Enabled command and restored focus.");
        Pointer(UiPointerKind.Touch, UiPointerPhase.Down, UiPointerButton.Primary);
        input.Update();
        Pointer(UiPointerKind.Touch, UiPointerPhase.Up, UiPointerButton.Primary);
        Check(layer.HasModal && primary == 0, "Long press consumes the original release.");
        input.HandleCommand(UiCommand.Cancel);
        Pointer(UiPointerKind.Touch, UiPointerPhase.Down, UiPointerButton.Primary);
        Pointer(UiPointerKind.Touch, UiPointerPhase.Move, UiPointerButton.Primary, 70);
        input.Update();
        Pointer(UiPointerKind.Touch, UiPointerPhase.Cancel, UiPointerButton.Primary);
        Check(!layer.HasModal && input.HandleCommand(UiCommand.ContextMenu), "Dragging cancels the hold, controller command opens the menu.");
    }

    private sealed class PopupFont : Font
    {
        internal readonly List<PreparedTextRun> Prepared = [];
        internal readonly List<PreparedTextRun> Drawn = [];
        internal override PreparedTextRun PrepareRun(string text, bool? rightToLeft, float pen)
        {
            var snapshot = new PopupSnapshot(this);
            var run = new PreparedTextRun(this, text, null, text.Length * 10 + .5f, new([]), snapshot);
            snapshot.Run = run;
            Prepared.Add(run);
            return run;
        }

        private sealed class PopupSnapshot(PopupFont font) : Font
        {
            internal PreparedTextRun Run;
            public override void DrawStringF(DrawingContext g, float x, float y, string text, Color color, FRect clip) => font.Drawn.Add(Run);
            public override void DrawStringMatrix(DrawingContext g, Transform2D matrix, string text, Color color) => font.Drawn.Add(Run);
        }
    }

    internal static void RetainedText()
    {
        using var driver = TestGraphics.Create(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var surface = driver.CreateRenderTarget(240, 180);
        var graphics = surface.GetGraphics(app.Render);
        try
        {
            using var popupFont = new PopupFont();
            string[] captions = ["甲乙", "Setting 設定"];
            float popupWidth = captions[1].Length * 10 + 24.5f;
            var page = new UiPanelNode();
            var combo = page.Add(new UiComboBoxNode { Layout = UiLayoutSpec.Absolute(0, 0, 64, 28), Font = popupFont });
            var layer = page.Add(new UiPopupLayerNode());
            combo.SetItems(captions);
            var context = new UiContextMenu { Font = popupFont };
            foreach (string caption in captions) context.AddItem(caption, _ => { });
            page.Measure(new(240, 180));
            page.Arrange(new(0, 0, 240, 180));
            var router = new UiInputRouter(page);

            void CheckPopup(Func<bool> open)
            {
                popupFont.Prepared.Clear();
                popupFont.Drawn.Clear();
                Check(open() && layer.TopModal.Bounds.Width == popupWidth, "Popup width uses the fractional prepared advance.");
                layer.TopModal.DrawTree(graphics);
                Check(popupFont.Prepared.Count == captions.Length && popupFont.Drawn.SequenceEqual(popupFont.Prepared),
                    "Each popup draws the same prepared run it measured.");
                layer.Close();
            }

            CheckPopup(() => combo.Open(router));
            CheckPopup(() => context.Open(router, combo));

            using var font = app.Fonts.Create(20);
            font.LayoutCachingEnabled = false;
            var order = VerticalColumnOrder.RightToLeft;
            var label = new UiLabelNode { Font = font, Text = "東京（AV）設定", VerticalColumns = order,
                Padding = new(2), Layout = new UiLayoutSpec { MaxHeight = 64 } };
            var other = new UiLabelNode { Font = font, Text = "列の順番", VerticalColumns = order };
            label.Measure(new(240, 180));
            var measured = label.BuildVerticalLayout(font, 60, order);
            Check(label.DesiredSize.Width == measured.Width + label.Padding.Horizontal &&
                label.DesiredSize.Height == measured.Height + label.Padding.Vertical, "Measure honors the label's maximum height and padding.");
            label.Arrange(new(0, 0, 140, 48));
            var arranged = label.BuildVerticalLayout(font, 44, order);
            Check(arranged.Width > measured.Width, "A shorter arranged height wraps to more columns.");
            other.Measure(new(240, 48));
            other.Arrange(new(140, 0, 100, 48));
            graphics.Clear(Color.Transparent);
            label.DrawTree(graphics);
            other.DrawTree(graphics);
            Check(driver.ReadArgb(surface).Any(pixel => pixel != 0), "A retained vertical label draws glyphs.");

            using (var scope = graphics.Borrow())
            {
                DrawingContext clipped = scope.Graphics;
                clipped.ClipRect(new(0, 0, 0, 0));
                void MeasureAndDrawLabels()
                {
                    label.Measure(new(240, 180));
                    other.Measure(new(240, 48));
                    label.DrawTree(clipped);
                    other.DrawTree(clipped);
                }
                for (int i = 0; i < 1000; i++) MeasureAndDrawLabels();
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) MeasureAndDrawLabels();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Check(allocated == 0 && ReferenceEquals(measured, label.BuildVerticalLayout(font, 60, order)) &&
                    ReferenceEquals(arranged, label.BuildVerticalLayout(font, 44, order)),
                    $"Interleaving separately constrained vertical labels allocated {allocated} bytes.");
            }

            font.ScaleX = 2;
            var scaled = label.BuildVerticalLayout(font, 44, order);
            Check(scaled.Width == arranged.Width * 2, "A font metric change invalidates the retained vertical layout.");
            label.MaxLines = 1;
            label.Trimming = TextTrimming.Ellipsis;
            Check(label.BuildVerticalLayout(font, 44, order).Width < scaled.Width, "Column limits invalidate the retained vertical layout.");
        }
        finally { graphics.PrepareForReuse(); }
    }

    internal static void MarkdownReading()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var app = new TestApp(driver);
        app.Initialize();
        using var font = app.Fonts.Create(12);
        var scroll = new UiScrollViewNode { Layout = UiLayoutSpec.Size(180, 42), BounceEnabled = false };
        var view = scroll.Add(new UiMarkdownNode { Font = font, Markdown =
            "# Intro\n\n| Item | Value |\n| :--- | ---: |\n| [图鉴](#notes) | 100 |\n| e\u0301 | 2 |\n\n## Notes\n\nDetails\n\n## Notes\n\nEnd\n\nMore\n\nEnd" });
        scroll.Measure(new(180, 42)); scroll.Arrange(new(0,0,180,42));
        Check(view.PlainText.Contains("Item\tValue\n图鉴\t100\ne\u0301\t2") && view.Children.Single().AccessibleName == "图鉴", "Native table cell order, plain text and delegated links.");
        Check(view.TryGetHeadingOffset("notes", out float y) && view.TryGetHeadingOffset("#notes-1", out float later) && later > y &&
            view.ScrollToHeading("#notes") && Math.Abs(scroll.ScrollY - y) < .1f && !view.ScrollToHeading("missing"), "Unique heading anchors and exact scroll alignment.");
        string copy = null;
        view.CopyRequested = s => copy = s;
        view.SelectText(view.PlainText.IndexOf("e\u0301", StringComparison.Ordinal) + 1, 1);
        Check(view.CopySelection() && copy == "e\u0301", "Selection preserves a grapheme cluster.");
        view.SelectText(0, view.PlainText.Length);
        Check(view.SelectedText.Contains("图鉴\t100"), "Full selection includes table separators.");
        view.Markdown = "[Link text](help:item) after";
        view.Measure(new(180, 42)); view.Arrange(new(0,0,180,42));
        var input = new UiInputRouter(view);
        int activated = 0;
        view.LinkActivated = _ => activated++;
        var link = view.Children.Single().GetAbsoluteBounds();
        var from = new UiPoint(link.Left + 1, link.Center.Y);
        var to = new UiPoint(link.Right + 20, link.Center.Y);
        void Mouse(UiPointerPhase phase, UiPoint point) => input.HandlePointer(new(UiPointerKind.Mouse, 0, point, point, UiPointerButton.Primary, phase, 0, true));
        Mouse(UiPointerPhase.Down, from); Mouse(UiPointerPhase.Move, to); Mouse(UiPointerPhase.Up, to);
        Check(view.SelectionLength > 0 && activated == 0, "A selection drag across a link cannot activate it.");
        Mouse(UiPointerPhase.Down, from); Mouse(UiPointerPhase.Up, from);
        Check(activated == 1 && view.SelectionLength == 0, "A new click delegates the destination once.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
