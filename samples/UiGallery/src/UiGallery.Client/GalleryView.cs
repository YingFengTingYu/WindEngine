using WindEngine.UI;

namespace WindEngine.Samples.UiGallery
{
    internal sealed class GalleryView : UiPanelNode
    {
        private const float PreviewWidth = 768;
        private const float PreviewHeight = 440;
        private const float HeaderHeight = 56;
        private const float Gap = 16;
        private const float ScrollbarWidth = 12;
        private static readonly Color surface = new(24, 34, 49);
        private static readonly Color inset = new(17, 26, 39);
        private static readonly Color border = new(48, 64, 85);
        private static readonly Color ink = new(239, 244, 251);
        private static readonly Color muted = new(166, 185, 206);
        private static readonly Color accent = new(235, 211, 91);
        private static readonly Color selection = new(42, 59, 80);
        private static readonly Color hover = new(54, 77, 102);
        private static readonly Uri documentation = new("https://github.com/YingFengTingYu/WindEngine/blob/main/docs/wiki/输入界面与本地化.md");
        private static readonly Uri repository = new("https://github.com/YingFengTingYu/WindEngine");

        private readonly Font bodyFont;
        private readonly Font detailFont;
        private readonly Font headingFont;
        private readonly UiPanelNode workspacePane;
        private readonly UiScrollViewNode workspace;
        private readonly UiPanelNode page;
        private readonly UiStackPanelNode homePanel;
        private readonly UiPanelNode catalog;
        private readonly UiScrollViewNode catalogScroll;
        private readonly UiButtonNode homeButton;
        private readonly UiPanelNode demoHeading;
        private readonly UiPanelNode previewPanel;
        private readonly UiScrollViewNode previewScroll;
        private readonly UiLabelNode title;
        private readonly UiLabelNode description;
        private readonly UiLabelNode hint;
        private readonly UiPanelNode sourcePanel;
        private readonly UiComboBoxNode snippetPicker;
        private readonly UiScrollViewNode sourceScroll;
        private readonly UiLabelNode code;
        private readonly UiButtonNode copy;
        private readonly UiPanelNode eventsPanel;
        private readonly UiLabelNode emptyLog;
        private readonly UiLabelNode emptyCatalog;
        private readonly UiLabelNode previewError;
        private readonly Dictionary<string, UiExpanderNode> categories = [];
        private readonly HashSet<string> expandedGroups = [];
        private readonly Dictionary<string, UiButtonNode> navigation = [];
        private readonly (UiLabelNode Control, UiLabelNode Value)[] logRows = new (UiLabelNode, UiLabelNode)[5];
        private GalleryDemo activeDemo;
        private UiButtonNode catalogItemToReveal;
        private bool filtering;
        private long copyRequest;

        internal UiPanelNode Preview { get; }

        internal GalleryView(GalleryApp app, Action<string> select, Action reset)
        {
            Layout = UiLayoutSpec.Fill();
            bodyFont = app.Fonts.Create(19);
            detailFont = app.Fonts.Create(16);
            headingFont = app.Fonts.Create(23);

            var header = Add(new UiPanelNode { FillColor = surface, Layout = UiLayoutSpec.Top(0, 0, 0, HeaderHeight) });
            Label(header, "WindEngine 控件实验室", headingFont, ink, UiLayoutSpec.Top(20, 0, 203, HeaderHeight));
            Link(header, "UI 文档", UiLayoutSpec.TopRight(111, 8, 83, 40), documentation, app);
            Link(header, "GitHub", UiLayoutSpec.TopRight(20, 8, 83, 40), repository, app);
            header.Add(new UiSeparatorNode { Layout = UiLayoutSpec.Bottom(0, 0, 0, 1), LineColor = border });

            catalog = Panel(this);
            workspacePane = Add(new UiPanelNode());
            workspace = Scroll(workspacePane, UiLayoutSpec.Stretch(0, 0, ScrollbarWidth, 0));
            AddScrollBar(workspacePane, workspace, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = ScrollbarWidth,
                HorizontalAlignment = UiHorizontalAlignment.Right
            });
            page = workspace.Add(new UiPanelNode());
            homePanel = Column(workspace);
            homePanel.Visible = false;
            homePanel.FillColor = surface;
            homePanel.BorderColor = border;
            homePanel.DrawBorder = true;
            homePanel.Padding = new UiThickness(24);
            var homeDocument = homePanel.Add(new UiMarkdownNode
            {
                Style = new UiMarkdownStyle
                {
                    Font = bodyFont, CodeFont = detailFont, TextColor = ink,
                    CodeBackground = selection, RuleColor = border
                },
                Markdown = GalleryCatalog.HomeMarkdown
            });
            homeDocument.LinkActivated = target =>
            {
                if (target.StartsWith('#'))
                    homeDocument.ScrollToHeading(target);
                else
                    select(target);
            };

            Label(catalog, "控件目录", headingFont, ink, UiLayoutSpec.Top(14, 8, 14, 32));
            var filter = catalog.Add(new UiTextInputNode
            {
                AccessibleName = "搜索控件目录", Placeholder = "搜索分类、名称或类型", Font = detailFont,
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
            catalogEntries.Spacing = 5;
            homeButton = Button(catalogEntries, "主页", new UiLayoutSpec { Height = 36 },
                () => select(GalleryCatalog.HomeId));
            homeButton.NormalColor = inset;
            homeButton.TextAlignment = UiHorizontalAlignment.Left;
            homeButton.Padding = new UiThickness(24, 0, 8, 0);
            foreach (string group in GalleryCatalog.Groups)
            {
                var section = catalogEntries.Add(new UiExpanderNode
                {
                    Title = group, Font = bodyFont, IsExpanded = false, Spacing = 2
                });
                section.Header.Layout = new UiLayoutSpec { Height = 36 };
                section.Header.Padding = new UiThickness(24, 0, 8, 0);
                section.Header.TextAlignment = UiHorizontalAlignment.Left;
                section.Header.TextColor = ink;
                section.Header.NormalColor = inset;
                section.Header.HoverColor = hover;
                section.Header.PressedColor = border;
                section.Header.FocusColor = accent;
                section.Header.Activated = _ =>
                {
                    if (filtering)
                        return;

                    if (section.IsExpanded)
                        expandedGroups.Add(group);
                    else
                        expandedGroups.Remove(group);
                };
                section.Content.Spacing = 2;
                categories.Add(group, section);
                foreach (GalleryDemo demo in GalleryCatalog.Demos.Where(demo => demo.Group == group))
                {
                    UiButtonNode button = Button(section.Content, demo.Title, new UiLayoutSpec { Height = 34 }, () => select(demo.Id));
                    button.Font = detailFont;
                    button.NormalColor = surface;
                    button.Padding = new UiThickness(32, 0, 8, 0);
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
            previewScroll = Scroll(stage, UiLayoutSpec.Fill());
            previewScroll.AllowPointerDragScroll = false;
            Preview = previewScroll.Add(new UiPanelNode());
            AddScrollBar(stage, previewScroll, UiOrientation.Horizontal, UiLayoutSpec.Bottom(0, 0, 0, ScrollbarWidth));
            previewError = Label(stage, "", bodyFont, accent, UiLayoutSpec.Stretch(16, 10, 16, 10), wrap: true);
            previewError.Visible = false;
            hint = Label(previewPanel, "", detailFont, muted, UiLayoutSpec.Bottom(12, 4, 12, 48), wrap: true);

            sourcePanel = Panel(page);
            PanelHeading(sourcePanel, "C# 用法");
            copy = Button(sourcePanel, "复制", UiLayoutSpec.TopRight(9, 6, 84, 31), CopyCode);
            Label(sourcePanel, "控件", detailFont, muted, UiLayoutSpec.Absolute(12, 48, 40, 36));
            snippetPicker = sourcePanel.Add(new UiComboBoxNode
            {
                AccessibleName = "选择要查看用法的控件", Font = detailFont,
                Layout = UiLayoutSpec.Top(56, 48, 9, 36), Padding = new UiThickness(10, 0),
                TextAlignment = UiHorizontalAlignment.Left, TextColor = ink, NormalColor = selection,
                HoverColor = hover, PressedColor = border, FocusColor = accent,
                PopupLayer = Add(new UiPopupLayerNode())
            });
            sourceScroll = Scroll(sourcePanel, UiLayoutSpec.Stretch(1, 91, 13, 13));
            sourceScroll.FillColor = inset;
            code = Label(sourceScroll, "", detailFont, ink, new UiLayoutSpec());
            code.Padding = new UiThickness(10);
            code.Trimming = TextTrimming.None;
            code.VerticalAlignment = UiVerticalAlignment.Top;
            AddScrollBar(sourcePanel, sourceScroll, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = 12,
                Margin = new UiThickness(0, 91, 1, 13), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            AddScrollBar(sourcePanel, sourceScroll, UiOrientation.Horizontal, UiLayoutSpec.Bottom(1, 1, 13, 12));
            snippetPicker.SelectionChanged += (_, _) => ShowSnippet();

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
            float pageWidth = Math.Max(1, Math.Min(1504, width - ScrollbarWidth) - 2 * Gap);
            float pageX = Math.Max(0, (width - ScrollbarWidth - pageWidth) / 2);
            float bodyTop = HeaderHeight + Gap;
            float bodyHeight = Math.Max(0, height - bodyTop - Gap);
            bool compact = pageWidth < 900;
            bool splitInspector = pageWidth >= 1000;
            float catalogWidth = compact ? pageWidth : 210;
            float compactCatalogHeight = homePanel.Visible ? 247 : Math.Clamp(height * .45f, 247, 420);
            float catalogHeight = compact ? Math.Min(compactCatalogHeight, bodyHeight * .5f) : bodyHeight;
            float mainX = compact ? 0 : catalogWidth + Gap;
            float mainY = compact ? catalogHeight + Gap : 0;
            float mainWidth = pageWidth - mainX;
            float mainHeight = Math.Max(0, bodyHeight - mainY);
            catalog.Layout = UiLayoutSpec.Absolute(pageX, bodyTop, catalogWidth, catalogHeight);
            workspacePane.Layout = UiLayoutSpec.Absolute(pageX + mainX, bodyTop + mainY, mainWidth + ScrollbarWidth, mainHeight);

            float inspectorWidth = splitInspector ? Math.Min(375, mainWidth * .33f) : mainWidth;
            float previewWidth = splitInspector ? mainWidth - inspectorWidth - Gap : mainWidth;
            float stageWidth = Math.Max(0, previewWidth - 2);
            float previewScrollbarHeight = stageWidth < PreviewWidth ? ScrollbarWidth : 0;
            float previewHeight = PreviewHeight + 100 + previewScrollbarHeight;
            const float headingHeight = 91;
            const float sourceHeight = 313;
            const float eventsHeight = 201;
            float previewY = headingHeight;
            float inspectorX = splitInspector ? previewWidth + Gap : 0;
            float sourceY = splitInspector ? previewY : previewY + previewHeight + Gap;
            float eventsY = sourceY + sourceHeight + Gap;
            float pageHeight = Math.Max(previewY + previewHeight, eventsY + eventsHeight);
            page.Layout = UiLayoutSpec.Size(mainWidth, pageHeight + Gap);
            homePanel.Layout = new UiLayoutSpec { Width = mainWidth, MinHeight = mainHeight };
            demoHeading.Layout = UiLayoutSpec.Size(mainWidth, headingHeight);
            previewPanel.Layout = UiLayoutSpec.Absolute(0, previewY, previewWidth, previewHeight);
            previewScroll.Layout = UiLayoutSpec.Stretch(0, 0, 0, previewScrollbarHeight);
            Preview.Layout = UiLayoutSpec.Absolute(Math.Max(0, (stageWidth - PreviewWidth) / 2), 0, PreviewWidth, PreviewHeight);
            sourcePanel.Layout = UiLayoutSpec.Absolute(inspectorX, sourceY, inspectorWidth, sourceHeight);
            eventsPanel.Layout = UiLayoutSpec.Absolute(inspectorX, eventsY, inspectorWidth, eventsHeight);
        }

        internal void Show(GalleryDemo demo)
        {
            Preview.ClearChildren();
            previewScroll.SetScrollOffset(0, 0);
            previewError.Visible = false;
            bool isHome = demo == null;
            bool pageChanged = activeDemo != demo || homePanel.Visible != isHome;
            homePanel.Visible = isHome;
            page.Visible = !isHome;
            if (pageChanged)
            {
                SelectInCatalog(demo);
                workspace.ScrollToTop();
            }
            if (isHome)
            {
                snippetPicker.Close();
                copyRequest++;
                return;
            }

            title.Text = demo.Title;
            description.Text = demo.Description;
            hint.Text = demo.Hint;
            if (pageChanged)
                snippetPicker.SetItems(demo.Snippets.Select(snippet => snippet.Name), 0);
            ShowSnippet();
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
            filtering = query.Length > 0;
            foreach (var category in categories.Values)
                category.Visible = false;

            bool hasMatches = false;
            foreach (GalleryDemo demo in GalleryCatalog.Demos)
            {
                bool matches = demo.Group.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Snippets.Any(snippet => snippet.TypeName.Contains(query, StringComparison.OrdinalIgnoreCase));
                navigation[demo.Id].Visible = matches;
                if (matches)
                {
                    categories[demo.Group].Visible = true;
                    hasMatches = true;
                }
            }

            foreach (var (group, category) in categories)
                category.IsExpanded = filtering ? category.Visible : expandedGroups.Contains(group);

            emptyCatalog.Visible = !hasMatches;
            catalogItemToReveal = null;
            catalogScroll.ScrollToTop();
        }

        private void SelectInCatalog(GalleryDemo demo)
        {
            if (activeDemo != null)
            {
                categories[activeDemo.Group].Header.NormalColor = inset;
                navigation[activeDemo.Id].NormalColor = surface;
                navigation[activeDemo.Id].TextColor = ink;
            }

            activeDemo = demo;
            homeButton.NormalColor = demo == null ? selection : inset;
            homeButton.TextColor = demo == null ? accent : ink;
            if (demo == null)
            {
                catalogItemToReveal = homeButton;
                return;
            }

            UiExpanderNode category = categories[demo.Group];
            category.Header.NormalColor = selection;
            expandedGroups.Add(demo.Group);
            if (category.Visible)
                category.IsExpanded = true;

            UiButtonNode button = navigation[demo.Id];
            button.NormalColor = selection;
            button.TextColor = accent;
            catalogItemToReveal = category.Visible && button.Visible ? button : null;
        }

        protected override void ArrangeChildren()
        {
            base.ArrangeChildren();
            if (catalogItemToReveal is { } button)
            {
                catalogItemToReveal = null;
                catalogScroll.BringIntoView(button);
            }
        }

        private void ShowSnippet()
        {
            code.Text = activeDemo.Snippets[snippetPicker.SelectedIndex].Code;
            copyRequest++;
            copy.Text = "复制";
            sourceScroll.SetScrollOffset(0, 0);
        }

        private async void CopyCode()
        {
            long request = ++copyRequest;
            copy.Text = "复制中";
            bool accepted = false;
            try
            {
                if (Services?.TextInput is IAsyncClipboardHandler clipboard)
                    accepted = await clipboard.TrySetClipboardTextAsync(code.Text);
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
            HoverColor = hover, PressedColor = border, FocusColor = accent, Activated = _ => activate()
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
