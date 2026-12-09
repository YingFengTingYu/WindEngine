using WindEngine.UI;

namespace WindEngine.Samples.UiGallery
{
    internal sealed class GalleryView : UiPanelNode
    {
        private const float PreviewWidth = 768;
        private const float PreviewHeight = 440;
        private const float Gap = 16;
        private static readonly Color surface = new(24, 34, 49);
        private static readonly Color inset = new(17, 26, 39);
        private static readonly Color border = new(48, 64, 85);
        private static readonly Color ink = new(239, 244, 251);
        private static readonly Color muted = new(166, 185, 206);
        private static readonly Color accent = new(235, 211, 91);
        private static readonly Color selection = new(42, 59, 80);
        private static readonly Uri documentation = new("https://github.com/YingFengTingYu/WindEngine/blob/main/docs/wiki/输入界面与本地化.md");
        private static readonly Uri repository = new("https://github.com/YingFengTingYu/WindEngine");

        private readonly Font bodyFont;
        private readonly Font detailFont;
        private readonly Font headingFont;
        private readonly UiScrollViewNode workspace;
        private readonly UiPanelNode page;
        private readonly UiPanelNode catalog;
        private readonly UiScrollViewNode catalogScroll;
        private readonly UiPanelNode demoHeading;
        private readonly UiPanelNode previewPanel;
        private readonly UiLabelNode title;
        private readonly UiLabelNode description;
        private readonly UiLabelNode hint;
        private readonly UiPanelNode sourcePanel;
        private readonly UiScrollViewNode sourceScroll;
        private readonly UiLabelNode code;
        private readonly UiScrollViewNode typeScroll;
        private readonly UiLabelNode types;
        private readonly UiButtonNode copy;
        private readonly UiPanelNode eventsPanel;
        private readonly UiLabelNode emptyLog;
        private readonly UiLabelNode emptyCatalog;
        private readonly UiLabelNode previewError;
        private readonly Dictionary<string, UiPanelNode> categories = [];
        private readonly Dictionary<string, UiButtonNode> navigation = [];
        private readonly (UiLabelNode Control, UiLabelNode Value)[] logRows = new (UiLabelNode, UiLabelNode)[5];
        private GalleryDemo activeDemo;
        private long copyRequest;

        internal UiPanelNode Preview { get; }

        internal GalleryView(GalleryApp app, Action<string> select, Action reset)
        {
            Layout = UiLayoutSpec.Fill();
            bodyFont = app.Fonts.Create(19);
            detailFont = app.Fonts.Create(16);
            headingFont = app.Fonts.Create(23);

            var header = Add(new UiPanelNode { FillColor = surface, Layout = UiLayoutSpec.Top(0, 0, 0, 56) });
            Label(header, "WindEngine 控件实验室", headingFont, ink, UiLayoutSpec.Absolute(20, 0, 310, 56));
            Link(header, "UI 文档", UiLayoutSpec.TopRight(111, 8, 83, 40), documentation, app);
            Link(header, "GitHub", UiLayoutSpec.TopRight(20, 8, 83, 40), repository, app);
            header.Add(new UiSeparatorNode { Layout = UiLayoutSpec.Bottom(0, 0, 0, 1), LineColor = border });

            workspace = Scroll(this, UiLayoutSpec.Stretch(0, 56, 12, 0));
            AddScrollBar(this, workspace, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = 12,
                Margin = new UiThickness(0, 56, 0, 0), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            page = workspace.Add(new UiPanelNode());

            catalog = Panel(page);
            Label(catalog, "控件目录", headingFont, ink, UiLayoutSpec.Top(14, 8, 14, 32));
            var filter = catalog.Add(new UiTextInputNode
            {
                AccessibleName = "搜索控件目录", Placeholder = "搜索名称或类型", Font = bodyFont,
                FillColor = inset, TextColor = ink, PlaceholderColor = muted, BorderColor = border,
                FocusColor = accent, Layout = UiLayoutSpec.Top(14, 46, 14, 38)
            });
            catalogScroll = Scroll(catalog, UiLayoutSpec.Stretch(8, 92, 20, 8));
            AddScrollBar(catalog, catalogScroll, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = 12,
                Margin = new UiThickness(0, 92, 4, 8), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            var catalogEntries = Column(catalogScroll);
            foreach (string group in GalleryCatalog.Groups)
            {
                UiStackPanelNode section = Column(catalogEntries);
                categories.Add(group, section);
                Label(section, group, detailFont, muted, new UiLayoutSpec { Height = 25 });
                foreach (GalleryDemo demo in GalleryCatalog.Demos.Where(demo => demo.Group == group))
                {
                    UiButtonNode button = Button(section, demo.Title, new UiLayoutSpec { Height = 33 }, () => select(demo.Id));
                    button.NormalColor = surface;
                    button.Padding = new UiThickness(10, 0);
                    button.TextAlignment = UiHorizontalAlignment.Left;
                    navigation.Add(demo.Id, button);
                }
            }

            emptyCatalog = Label(catalogEntries, "没有匹配的控件。", bodyFont, muted, new UiLayoutSpec { Height = 44 });
            emptyCatalog.Visible = false;
            filter.TextChanged += (_, query) => Filter(query.Trim());

            demoHeading = page.Add(new UiPanelNode());
            title = Label(demoHeading, "", app.Fonts.Create(32), ink, UiLayoutSpec.Top(0, 0, 150, 45));
            description = Label(demoHeading, "", bodyFont, muted, UiLayoutSpec.Top(0, 46, 0, 49), wrap: true);
            Button(demoHeading, "重置演示", UiLayoutSpec.TopRight(0, 3, 124, 38), reset);

            previewPanel = Panel(page);
            PanelHeading(previewPanel, "交互预览");
            var stage = previewPanel.Add(new UiPanelNode { FillColor = inset, Layout = UiLayoutSpec.Stretch(1, 43, 1, 57) });
            Preview = stage.Add(new UiPanelNode());
            previewError = Label(stage, "", bodyFont, accent, UiLayoutSpec.Stretch(16, 10, 16, 10), wrap: true);
            previewError.Visible = false;
            hint = Label(previewPanel, "", detailFont, muted, UiLayoutSpec.Bottom(12, 4, 12, 48), wrap: true);

            sourcePanel = Panel(page);
            PanelHeading(sourcePanel, "C# 用法");
            copy = Button(sourcePanel, "复制", UiLayoutSpec.TopRight(9, 6, 84, 31), CopyCode);
            sourceScroll = Scroll(sourcePanel, UiLayoutSpec.Stretch(1, 43, 13, 84));
            sourceScroll.FillColor = inset;
            code = Label(sourceScroll, "", detailFont, ink, new UiLayoutSpec());
            code.Padding = new UiThickness(10);
            code.Trimming = TextTrimming.None;
            code.VerticalAlignment = UiVerticalAlignment.Top;
            AddScrollBar(sourcePanel, sourceScroll, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = 12,
                Margin = new UiThickness(0, 43, 1, 84), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            AddScrollBar(sourcePanel, sourceScroll, UiOrientation.Horizontal, UiLayoutSpec.Bottom(1, 72, 13, 12));
            typeScroll = Scroll(sourcePanel, UiLayoutSpec.Bottom(1, 1, 13, 71));
            types = Label(typeScroll, "", detailFont, muted, new UiLayoutSpec { AnchorMax = new(1, 0) }, wrap: true);
            types.Padding = new UiThickness(11, 4);
            types.Trimming = TextTrimming.None;
            AddScrollBar(sourcePanel, typeScroll, UiOrientation.Vertical, UiLayoutSpec.BottomRight(1, 1, 12, 71));

            eventsPanel = Panel(page);
            PanelHeading(eventsPanel, "交互事件");
            emptyLog = Label(eventsPanel, "操作预览中的控件后，事件会显示在这里。", detailFont, muted,
                UiLayoutSpec.Top(12, 47, 12, 55), wrap: true);
            for (int i = 0; i < logRows.Length; i++)
            {
                var row = eventsPanel.Add(new UiPanelNode
                {
                    FillColor = i % 2 == 0 ? inset : surface,
                    Layout = UiLayoutSpec.Top(1, 44 + i * 31, 1, 31)
                });
                logRows[i] = (
                    Label(row, "", detailFont, accent, UiLayoutSpec.Absolute(11, 0, 133, 31)),
                    Label(row, "", detailFont, ink, UiLayoutSpec.Top(150, 0, 10, 31)));
            }
        }

        internal void Resize(float width, float height)
        {
            float pageWidth = Math.Max(1, Math.Min(1504, width - 12) - 32);
            bool compact = pageWidth < 900;
            bool splitInspector = pageWidth >= 1000;
            float catalogWidth = compact ? pageWidth : 210;
            float catalogHeight = compact ? 247 : Math.Max(525, height - 88);
            float mainX = compact ? 0 : catalogWidth + Gap;
            float mainY = compact ? catalogHeight + Gap : 0;
            float mainWidth = pageWidth - mainX;
            float inspectorWidth = splitInspector ? Math.Min(375, mainWidth * .33f) : mainWidth;
            float previewWidth = splitInspector ? mainWidth - inspectorWidth - Gap : mainWidth;
            float previewScale = Math.Min(1, Math.Max(1, previewWidth - 2) / PreviewWidth);
            float previewHeight = MathF.Ceiling(PreviewHeight * previewScale) + 100;
            const float headingHeight = 91;
            const float sourceHeight = 313;
            const float eventsHeight = 201;
            float previewY = mainY + headingHeight;
            float inspectorX = splitInspector ? mainX + previewWidth + Gap : mainX;
            float sourceY = splitInspector ? previewY : previewY + previewHeight + Gap;
            float eventsY = sourceY + sourceHeight + Gap;
            float pageHeight = Math.Max(catalogHeight, Math.Max(previewY + previewHeight, eventsY + eventsHeight));
            page.Layout = UiLayoutSpec.Absolute(Math.Max(0, (width - 12 - pageWidth) / 2), Gap, pageWidth, pageHeight + Gap);
            catalog.Layout = UiLayoutSpec.Absolute(0, 0, catalogWidth, catalogHeight);
            demoHeading.Layout = UiLayoutSpec.Absolute(mainX, mainY, mainWidth, headingHeight);
            previewPanel.Layout = UiLayoutSpec.Absolute(mainX, previewY, previewWidth, previewHeight);
            Preview.Layout = UiLayoutSpec.Absolute(Math.Max(0, (previewWidth - 2 - PreviewWidth * previewScale) / 2), 0,
                PreviewWidth, PreviewHeight);
            Preview.ScaleX = Preview.ScaleY = previewScale;
            sourcePanel.Layout = UiLayoutSpec.Absolute(inspectorX, sourceY, inspectorWidth, sourceHeight);
            eventsPanel.Layout = UiLayoutSpec.Absolute(inspectorX, eventsY, inspectorWidth, eventsHeight);
        }

        internal void Show(GalleryDemo demo)
        {
            Preview.ClearChildren();
            previewError.Visible = false;
            title.Text = demo.Title;
            description.Text = demo.Description;
            hint.Text = demo.Hint;
            types.Text = string.Join(" · ", demo.Types);
            code.Text = demo.Code;
            copyRequest++;
            copy.Text = "复制";
            sourceScroll.SetScrollOffset(0, 0);
            typeScroll.ScrollToTop();
            if (activeDemo != null)
                navigation[activeDemo.Id].NormalColor = surface;

            activeDemo = demo;
            navigation[demo.Id].NormalColor = selection;
            emptyLog.Visible = true;
            foreach (var (control, value) in logRows)
                control.Parent.Visible = false;
        }

        internal void ShowError(string error)
        {
            previewError.Text = $"演示加载失败\n{error}";
            previewError.Visible = true;
            Report("演示加载失败", error);
        }

        internal void Report(string control, string value)
        {
            for (int i = logRows.Length - 1; i > 0; i--)
            {
                logRows[i].Control.Text = logRows[i - 1].Control.Text;
                logRows[i].Value.Text = logRows[i - 1].Value.Text;
                logRows[i].Control.Parent.Visible = logRows[i - 1].Control.Parent.Visible;
            }

            logRows[0].Control.Text = control;
            logRows[0].Value.Text = value;
            logRows[0].Control.Parent.Visible = true;
            emptyLog.Visible = false;
        }

        private void Filter(string query)
        {
            foreach (var category in categories.Values)
                category.Visible = false;

            bool hasMatches = false;
            foreach (GalleryDemo demo in GalleryCatalog.Demos)
            {
                bool matches = demo.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Types.Any(type => type.Contains(query, StringComparison.OrdinalIgnoreCase));
                navigation[demo.Id].Visible = matches;
                if (matches)
                {
                    categories[demo.Group].Visible = true;
                    hasMatches = true;
                }
            }

            emptyCatalog.Visible = !hasMatches;
            catalogScroll.ScrollToTop();
        }

        private async void CopyCode()
        {
            long request = ++copyRequest;
            copy.Text = "复制中";
            bool accepted = false;
            try
            {
                if (Services?.TextInput is IAsyncClipboardHandler clipboard)
                    accepted = await clipboard.TrySetClipboardTextAsync(activeDemo.Code);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            if (request == copyRequest) copy.Text = accepted ? "已复制" : "复制失败";
        }

        private static UiPanelNode Panel(UiNode parent) => parent.Add(new UiPanelNode
        {
            FillColor = surface, BorderColor = border, DrawBorder = true
        });

        private void PanelHeading(UiPanelNode parent, string text)
        {
            var header = parent.Add(new UiPanelNode { FillColor = selection, Layout = UiLayoutSpec.Top(1, 1, 1, 42) });
            Label(header, text, bodyFont, ink, UiLayoutSpec.Stretch(11, 0, 0, 0));
        }

        private static UiStackPanelNode Column(UiNode parent) => parent.Add(new UiStackPanelNode
        {
            Orientation = UiOrientation.Vertical, HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
            Spacing = 3, Layout = new UiLayoutSpec { AnchorMax = new(1, 0) }
        });

        private static UiLabelNode Label(UiNode parent, string text, Font font, Color color, UiLayoutSpec layout, bool wrap = false) =>
            parent.Add(new UiLabelNode
            {
                Text = text, Font = font, TextColor = color, Layout = layout,
                Wrapping = wrap ? UiTextWrapping.Wrap : UiTextWrapping.NoWrap, Trimming = TextTrimming.Ellipsis
            });

        private UiButtonNode Button(UiNode parent, string text, UiLayoutSpec layout, Action activate) => parent.Add(new UiButtonNode
        {
            Text = text, Font = bodyFont, Layout = layout, TextColor = ink, NormalColor = selection,
            HoverColor = new Color(54, 77, 102), PressedColor = border, FocusColor = accent, Activated = _ => activate()
        });

        private void Link(UiNode parent, string text, UiLayoutSpec layout, Uri url, GalleryApp app) => parent.Add(new UiHyperlinkNode
        {
            Text = text, Font = detailFont, Layout = layout, TextColor = ink,
            Activated = _ => app.Interaction.OpenUrlAsync(url)
        });

        private static UiScrollViewNode Scroll(UiNode parent, UiLayoutSpec layout) => parent.Add(new UiScrollViewNode
        {
            Layout = layout, BounceEnabled = false
        });

        private static void AddScrollBar(UiNode parent, UiScrollViewNode view, UiOrientation orientation, UiLayoutSpec layout)
        {
            var bar = parent.Add(new UiScrollbarNode
            {
                BoundScrollView = view, Orientation = orientation, Layout = layout,
                TrackColor = inset, ThumbColor = border, Visible = false
            });
            view.ScrollChanged += _ => bar.Visible = orientation == UiOrientation.Vertical
                ? view.ContentSize.Height > view.ViewportSize.Height
                : view.ContentSize.Width > view.ViewportSize.Width;
        }
    }
}
