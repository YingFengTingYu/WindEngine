using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.UI.Overlays;
using static WindEngine.Samples.UiGallery.GalleryStyle;
using WindEngine.Fonts;
using WindEngine.Text;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;
using WindEngine.UI.Styling;

namespace WindEngine.Samples.UiGallery
{
    internal sealed class GalleryView : UiPanelNode
    {
        private const float PreviewWidth = 768;
        private const float PreviewHeight = 440;
        private const float HeaderHeight = 60;
        private const float Gap = 20;
        private const float ScrollbarWidth = 8;
        private static readonly Uri repository = new("https://github.com/YingFengTingYu/WindEngine");

        private readonly Font bodyFont;
        private readonly Font detailFont;
        private readonly Font headingFont;
        private readonly UiPanelNode workspacePane;
        private readonly UiScrollViewNode workspace;
        private readonly UiStackPanelNode page;
        private readonly GalleryHome homePanel;
        private readonly UiPanelNode catalog;
        private readonly UiScrollViewNode catalogScroll;
        private readonly UiButtonNode homeButton;
        private readonly UiButtonNode catalogToggle;
        private readonly UiHyperlinkNode projectLink;
        private readonly UiLabelNode device;
        private readonly UiLabelNode brand;
        private readonly UiLabelNode emptyCatalog;
        private readonly Action reset;
        private readonly GalleryApp app;
        private readonly Action<string> select;
        private readonly Font titleFont;
        private readonly Font smallFont;
        private readonly UiPopupLayerNode popup;
        private readonly Queue<string> recentEvents = new();
        private readonly List<(string Id, UiStackPanelNode Content)> articles = [];
        private UiLabelNode eventLog;
        private UiLabelNode title;
        private UiLabelNode hintLabel;
        private UiExpanderNode events;
        private UiStackPanelNode lessonSteps;
        private UiStackPanelNode guideToReveal;
        private readonly UiLabelNode resultCount;
        private bool previewsOnly;
        private UiComboBoxNode picker;
        private UiStackPanelNode sampleCode;
        private float articleWidth;
        private readonly Dictionary<string, UiExpanderNode> categories = [];
        private readonly HashSet<string> expandedGroups = [];
        private readonly Dictionary<string, UiButtonNode> navigation = [];
        private readonly Dictionary<string, string> searchText = [];
        private GalleryDemo activeDemo;
        private UiButtonNode catalogItemToReveal;
        private string searchQuery = "";
        private bool filtering;
        private bool catalogOpen;
        private float lastWidth;
        private float lastHeight;
        internal sealed record PreviewBlock(UiPanelNode Panel, UiScrollViewNode Scroll, UiPanelNode Content,
            UiLabelNode Error, UiButtonNode Guide, bool FixedWidth, GraphicsLab Lab);

        internal PreviewBlock Preview { get; private set; }
        internal int ExampleIndex => picker?.SelectedIndex ?? 0;

        internal GalleryView(GalleryApp app, Action<string> select, Action reset)
        {
            this.app = app;
            this.select = select;
            this.reset = reset;
            Layout = UiLayoutSpec.Fill();
            bodyFont = app.Fonts.Create(18);
            detailFont = app.Fonts.Create(16);
            headingFont = app.Fonts.Create(21);
            titleFont = app.Fonts.Create(27);
            smallFont = app.Fonts.Create(12);

            var header = Add(new UiPanelNode { FillColor = Surface, Layout = UiLayoutSpec.Top(0, 0, 0, HeaderHeight) });
            for (int i = 0; i < 3; i++)
                header.Add(new UiPanelNode { FillColor = Accent, Layout = UiLayoutSpec.Absolute(20 + i * 4, 19 + i * 8, 28 - i * 4, 5) });
            var logo = ActionButton(header, "WindEngine", headingFont, UiLayoutSpec.Absolute(55, 6, 138, 48), () => select(GalleryCatalog.HomeId));
            logo.NormalColor = Surface;
            logo.AccessibleName = "WindEngine 教程首页";
            brand = Label(header, "/   交互教程", detailFont, Muted, UiLayoutSpec.Absolute(204, 0, 130, HeaderHeight));
            device = Label(header, app.Render.RenderDevice.RenderEffectBackend, detailFont, Accent, UiLayoutSpec.TopRight(122, 0, 260, HeaderHeight));
            device.HorizontalAlignment = UiHorizontalAlignment.Right;
            catalogToggle = Button(header, "目录", UiLayoutSpec.TopRight(12, 10, 68, 40), () =>
            {
                catalogOpen = !catalogOpen;
                Resize(lastWidth, lastHeight);
            });
            projectLink = Link(header, "GitHub", UiLayoutSpec.TopRight(20, 8, 83, 40), repository, app);
            header.Add(new UiSeparatorNode { Layout = UiLayoutSpec.Bottom(0, 0, 0, 1), LineColor = Border });

            catalog = Add(new UiPanelNode { FillColor = Surface });
            workspacePane = Add(new UiPanelNode());
            workspace = Scroll(workspacePane, UiLayoutSpec.Stretch(0, 0, ScrollbarWidth, 0));
            AddScrollBar(workspacePane, workspace, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = ScrollbarWidth,
                HorizontalAlignment = UiHorizontalAlignment.Right
            });
            page = Column(workspace);
            page.Padding = new UiThickness(0, 0, 0, 28);
            page.Spacing = 12;
            homePanel = workspace.Add(new GalleryHome(app, select, bodyFont, detailFont, headingFont));
            popup = Add(new UiPopupLayerNode());

            resultCount = Label(catalog, $"全部 {GalleryCatalog.Demos.Length} 课", detailFont, Muted, UiLayoutSpec.Top(18, 9, 120, 32));
            var liveOnly = Button(catalog, "只看演示", UiLayoutSpec.TopRight(14, 8, 98, 32), () => { });
            liveOnly.Activated = _ =>
            {
                previewsOnly = !previewsOnly;
                liveOnly.Text = previewsOnly ? "显示全部" : "只看演示";
                liveOnly.TextColor = previewsOnly ? Accent : Ink;
                Filter(searchQuery);
            };
            liveOnly.NormalColor = Surface;
            var filter = catalog.Add(new UiTextInputNode
            {
                AccessibleName = "搜索课程目录", ClearButtonEnabled = true, Placeholder = "搜索课程或 API", Font = detailFont,
                FillColor = Inset, TextColor = Ink, PlaceholderColor = Muted, BorderColor = Border,
                FocusColor = Accent, Layout = UiLayoutSpec.Top(14, 46, 14, 38)
            });
            catalogScroll = Scroll(catalog, UiLayoutSpec.Stretch(8, 92, 20, 8));
            AddScrollBar(catalog, catalogScroll, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = 12,
                Margin = new UiThickness(0, 92, 4, 8), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            var catalogEntries = Column(catalogScroll);
            catalogEntries.Spacing = 5;
            homeButton = Button(catalogEntries, "学习首页", new UiLayoutSpec { Height = 36 },
                () => select(GalleryCatalog.HomeId));
            homeButton.NormalColor = Surface;
            homeButton.TextAlignment = UiHorizontalAlignment.Left;
            homeButton.Padding = new UiThickness(24, 0, 8, 0);
            expandedGroups.Add(GalleryCatalog.Groups[0]);
            foreach (string group in GalleryCatalog.Groups)
            {
                var lessons = GalleryCatalog.Demos.Where(demo => demo.Categories.Contains(group));
                var section = AddCategory(catalogEntries, group, group, false);
                section.IsExpanded = expandedGroups.Contains(group);
                foreach (var chapter in lessons.GroupBy(demo => demo.Group))
                {
                    var parent = chapter.Key == group ? section : AddCategory(section.Content, chapter.Key, chapter.Key[(group.Length + 1)..], true);
                    foreach (GalleryDemo demo in chapter)
                    {
                        UiButtonNode button = Button(parent.Content, demo.Title, new UiLayoutSpec { Height = 34 }, () => select(demo.Id));
                        button.Font = demo.Title.Length > 16 ? smallFont : detailFont;
                        button.NormalColor = Surface;
                        button.Padding = new UiThickness(chapter.Key == group ? 27 : 38, 0, 6, 0);
                        button.TextAlignment = UiHorizontalAlignment.Left;
                        navigation.Add(demo.Id, button);
                    }
                }
            }

            emptyCatalog = Label(catalogEntries, "没有找到对应的课程。", bodyFont, Muted, new UiLayoutSpec { Height = 44 });
            emptyCatalog.Visible = false;
            filter.TextChanged += (_, query) => Filter(query.Trim());
        }

        internal void Update(double seconds)
        {
            if (homePanel.Visible)
                homePanel.Update(seconds);
        }

        internal void CloseCatalog()
        {
            if (!catalogOpen) return;
            catalogOpen = false;
            Resize(lastWidth, lastHeight);
        }

        internal void Resize(float width, float height)
        {
            lastWidth = width;
            lastHeight = height;
            bool compact = width < 860;
            catalogToggle.Visible = compact;
            catalogToggle.Text = catalogOpen ? "收起" : "目录";
            device.Visible = projectLink.Visible = !compact;
            brand.Visible = width >= 430;
            catalog.Visible = !compact || catalogOpen;
            float gutter = compact ? 10 : Gap;
            float catalogWidth = compact ? width : 262;
            float mainX = (compact ? 0 : catalogWidth) + gutter;
            float mainWidth = Math.Max(1, width - mainX - gutter - ScrollbarWidth);
            float bodyHeight = Math.Max(0, height - HeaderHeight);
            catalog.Layout = UiLayoutSpec.Absolute(0, HeaderHeight, catalogWidth, bodyHeight);
            workspacePane.Visible = !compact || !catalogOpen;
            workspacePane.Layout = UiLayoutSpec.Absolute(mainX, HeaderHeight + gutter,
                mainWidth + ScrollbarWidth, Math.Max(0, bodyHeight - gutter));

            articleWidth = Math.Min(mainWidth, 1080);
            float left = (mainWidth - articleWidth) / 2;
            page.Layout = new UiLayoutSpec { Width = articleWidth, Offset = new(left, 0) };
            homePanel.Resize(articleWidth);
            homePanel.Layout.Offset = new(left, 0);
            if (activeDemo == null)
                return;
            bool narrow = articleWidth < 570;
            title.Layout = UiLayoutSpec.Top(0, 30, narrow ? 0 : 170, 44);
            title.Font = narrow ? headingFont : titleFont;
            foreach (var step in lessonSteps.Children.OfType<UiExpanderNode>())
            {
                float lines = FitLabel(step.Header.Children.OfType<UiLabelNode>().Single(), articleWidth - 42);
                step.Header.Layout.Height = Math.Max(50, 14 + lines * bodyFont.GetLineSpacing());
            }
            if (Preview != null)
                SizePreview(Preview);
            else
                FitLabel(hintLabel, articleWidth);
        }

        private static float FitLabel(UiLabelNode label, float width)
        {
            // Avoid paragraph layout for short labels. Only measure text that might wrap.
            width = Math.Max(1, width);
            float lines = label.Text.Length * label.Font.GetLineSpacing() <= width
                ? 1 : MathF.Ceiling(label.Font.StringWidth(label.Text) / width);
            label.Wrapping = lines > 1 ? UiTextWrapping.Wrap : UiTextWrapping.NoWrap;
            return lines;
        }

        internal void Show(GalleryDemo demo)
        {
            popup.Close();
            page.ClearChildren();
            lessonSteps = null;
            guideToReveal = null;
            title = null;
            recentEvents.Clear();
            Preview = null;
            eventLog = null;
            events = null;
            hintLabel = null;
            sampleCode = null;
            picker = null;
            SelectInCatalog(demo);
            catalogOpen = false;
            workspace.ScrollToTop();
            homePanel.Visible = demo == null;
            page.Visible = demo != null;
            if (demo == null)
                return;

            int index = Array.IndexOf(GalleryCatalog.CourseOrder, demo);
            var lessonHeader = page.Add(new UiPanelNode { Layout = new() { Height = 74 } });
            Label(lessonHeader, demo.Group.Replace("/", "   /   "), detailFont, Accent, UiLayoutSpec.Top(0, 0, 158, 28));
            title = Label(lessonHeader, demo.Title, titleFont, Ink, UiLayoutSpec.Top(0, 30, 0, 44));
            if (index > 0)
                Button(lessonHeader, "上一课", UiLayoutSpec.TopRight(80, 0, 72, 32), () => select(GalleryCatalog.CourseOrder[index - 1].Id));
            var next = GalleryCatalog.CourseOrder.ElementAtOrDefault(index + 1);
            Button(lessonHeader, next == null ? "首页" : "下一课", UiLayoutSpec.TopRight(0, 0, 72, 32), () => select(next?.Id ?? GalleryCatalog.HomeId));

            var lab = GraphicsLab.All.FirstOrDefault(item => item.Id == demo.Id);
            if (demo.Lesson.HasPreview)
                AddPreview(demo, lab);
            else
                hintLabel = Label(page, demo.Description, bodyFont, Muted, new UiLayoutSpec { AnchorMax = new(1, 0) });

            // Only keep static teaching material. Preview nodes, input handlers and leases belong to this visit.
            int cached = articles.FindIndex(item => item.Id == demo.Id);
            UiStackPanelNode article;
            if (cached >= 0)
            {
                article = page.Add(articles[cached].Content);
                articles.RemoveAt(cached);
            }
            else
            {
                article = Column(page);
                article.Spacing = 6;
                AddSections(article, demo, lab);
            }
            articles.Add((demo.Id, article));
            lessonSteps = article;
            if (articles.Count > 5)
                articles.RemoveAt(0);

            if (demo.Lesson.HasPreview)
            {
                Preview.Guide.Activated = _ =>
                {
                    var first = article.Children.OfType<UiExpanderNode>().First();
                    first.IsExpanded = true;
                    guideToReveal = article;
                    InvalidateArrange();
                };
            }

            if (next != null)
            {
                var advance = Button(page, "", new UiLayoutSpec { Height = 52 }, () => select(next.Id));
                advance.AccessibleName = $"下一课 {next.Title}";
                Label(advance, $"下一课    /    {next.Title}   →", bodyFont, Accent, UiLayoutSpec.Stretch(18, 0, 12, 0));
            }
        }

        private void AddPreview(GalleryDemo demo, GraphicsLab lab)
        {
            var panel = Panel(page);
            var header = panel.Add(new UiPanelNode { Layout = UiLayoutSpec.Top(1, 1, 1, 48), FillColor = Surface });
            if (lab == null)
            {
                header.Add(new UiPanelNode { FillColor = Accent, Layout = UiLayoutSpec.Absolute(16, 20, 8, 8) });
                Label(header, "交互预览", detailFont, Ink, UiLayoutSpec.Top(35, 0, 112, 48));
            }
            else
            {
                picker = header.Add(new UiComboBoxNode
                {
                    Layout = UiLayoutSpec.Stretch(8, 6, 106, 6), Font = detailFont,
                    NormalColor = Selection, HoverColor = Hover, TextColor = Accent,
                    AccessibleName = "切换绘制示例", PopupLayer = popup
                });
                picker.SetItems(lab.Examples.Select(item => item.Snippet.Name), 0);
                picker.SelectionChanged += (_, _) => SetExample(lab);
            }
            var guide = Button(header, "看讲解 ↓", UiLayoutSpec.TopRight(106, 6, 90, 36), () => { });
            guide.TextColor = Accent;
            guide.NormalColor = Surface;
            Button(header, "重置演示", UiLayoutSpec.TopRight(8, 6, 90, 36), reset);
            var stage = panel.Add(new UiPanelNode { FillColor = Inset });
            var scroll = Scroll(stage, UiLayoutSpec.Fill());
            scroll.AllowPointerDragScroll = demo.Lesson.FixedPreview;
            var content = scroll.Add(new UiPanelNode());
            AddScrollBar(stage, scroll, UiOrientation.Horizontal, UiLayoutSpec.Bottom(0, 0, 0, ScrollbarWidth));
            var error = Label(stage, "", bodyFont, Accent, UiLayoutSpec.Stretch(16, 10, 16, 10), wrap: true);
            error.Visible = false;
            hintLabel = Label(panel, demo.Hint, detailFont, Muted, new());
            Preview = new(panel, scroll, content, error, guide, demo.Lesson.FixedPreview, lab);
            if (lab != null)
            {
                sampleCode = Column(page);
                SetExample(lab);
            }
            else
            {
                events = Disclosure(page, "交互记录", false);
                events.Visible = false;
                eventLog = Label(events.Content, "", detailFont, Muted,
                    new UiLayoutSpec { Height = 124 }, wrap: true);
                eventLog.VerticalAlignment = UiVerticalAlignment.Top;
                events.ExpandedChanged += (_, open) =>
                {
                    if (open) RefreshEventLog();
                };
            }
        }

        private void SetExample(GraphicsLab lab)
        {
            UpdatePickerLabel();
            var example = lab.Examples[ExampleIndex];
            hintLabel.Text = $"拖动滑块调整「{example.Parameter}」，观察 {example.Snippet.Name} 的绘制结果。";
            FitLabel(hintLabel, articleWidth - 32);
            sampleCode.ClearChildren();
            AddSource(sampleCode, example.Snippet);
        }

        private void UpdatePickerLabel()
        {
            var name = picker.SelectedText;
            picker.Text = (articleWidth < 490 ? name.Split(" / ")[0] : name) + " ▾";
        }

        private void SizePreview(PreviewBlock preview)
        {
            float stageWidth = Math.Max(1, articleWidth - 2);
            float contentWidth = preview.FixedWidth ? PreviewWidth : stageWidth;
            float height = preview.FixedWidth ? PreviewHeight : Math.Clamp(lastHeight - 345, 300, 418);
            float scrollbar = contentWidth > stageWidth ? ScrollbarWidth : 0;
            float hintHeight = articleWidth < 500 ? 80 : articleWidth < 760 ? 62 : 48;
            FitLabel(hintLabel, articleWidth - 32);
            preview.Panel.Layout = new UiLayoutSpec { Height = 50 + height + scrollbar + hintHeight };
            preview.Scroll.Parent.Layout = UiLayoutSpec.Stretch(1, 49, 1, hintHeight + 1);
            preview.Scroll.Layout = UiLayoutSpec.Stretch(0, 0, 0, scrollbar);
            preview.Content.Layout = UiLayoutSpec.Absolute(Math.Max(0, (stageWidth - contentWidth) / 2), 0, contentWidth, height);
            hintLabel.Layout = UiLayoutSpec.Bottom(16, 1, 16, hintHeight);
            preview.Guide.Visible = articleWidth >= (picker == null ? 310 : 540);
            if (picker != null)
            {
                picker.Layout = UiLayoutSpec.Stretch(8, 6, preview.Guide.Visible ? 204 : 106, 6);
                picker.Font = articleWidth < 490 ? smallFont : detailFont;
                UpdatePickerLabel();
            }
        }

        private UiExpanderNode Disclosure(UiNode parent, string text, bool numbered)
        {
            var section = parent.Add(new UiExpanderNode { IsExpanded = false, Spacing = 0 });
            section.Header.Layout = new() { Height = numbered ? 50 : 40 };
            section.Header.AccessibleName = text;
            section.Header.NormalColor = Surface;
            section.Header.HoverColor = Hover;
            section.Header.PressedColor = Selection;
            section.Header.TextColor = Muted;
            section.Header.FocusColor = Accent;
            Label(section.Header, text, numbered ? bodyFont : detailFont, numbered ? Ink : Muted,
                UiLayoutSpec.Stretch(26, 0, 16, 0));
            section.ExpandedChanged += (_, open) => section.Header.TextColor = open ? Accent : Muted;
            section.Content.Padding = new UiThickness(14, 12, 14, 16);
            section.Content.Spacing = 14;
            return section;
        }

        private void AddSections(UiStackPanelNode article, GalleryDemo demo, GraphicsLab lab)
        {
            var sections = LessonSections.Parse(demo, lab);
            var top = article.Add(new UiPanelNode { Layout = new() { Height = 38 } });
            Label(top, $"分步讲解    /    {sections.Count:00}", detailFont, Muted, UiLayoutSpec.Top(0, 0, 100, 38));
            if (demo.Lesson.HasPreview)
            {
                var back = Button(top, "回到演示 ↑", UiLayoutSpec.TopRight(0, 1, 106, 36), () => workspace.ScrollToTop());
                back.NormalColor = Background;
                back.TextColor = Accent;
            }
            int number = 0;
            var headings = new Dictionary<string, UiExpanderNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in sections)
            {
                string caption = part.ParentTitle == null ? part.Title : $"{part.ParentTitle} · {part.Title}";
                var section = Disclosure(article, $"{++number:00}     {caption}", true);
                if (part.ParentTitle != null)
                    headings.TryAdd(part.ParentTitle.Replace(' ', '-'), section);
                headings.TryAdd(part.Title.Replace(' ', '-'), section);
                section.ExpandedChanged += (_, open) =>
                {
                    if (!open || section.Content.Children.Count != 0)
                        return;
                    foreach (var block in part.Blocks)
                    {
                        if (block.Sample is { } example)
                        {
                            var run = Button(section.Content, "", new() { Height = 40 }, () =>
                            {
                                picker.SelectedIndex = Array.IndexOf(lab.Examples, example);
                                workspace.ScrollToTop();
                            });
                            run.AccessibleName = $"演示 {example.Snippet.Name}";
                            Label(run, run.AccessibleName + "    ↑", detailFont, Accent, UiLayoutSpec.Stretch(12, 0, 12, 0));
                        }
                        else if (block.Source is { } snippet)
                            AddSource(section.Content, snippet);
                        else
                            AddDocument(section.Content, demo, block.Markdown, headings);
                    }
                };
            }
        }

        private void AddDocument(UiNode parent, GalleryDemo demo, string text, Dictionary<string, UiExpanderNode> headings)
        {
            var document = parent.Add(new UiMarkdownNode
            {
                Style = new UiMarkdownStyle
                {
                    Font = bodyFont, CodeFont = detailFont, HeadingFont = headingFont, TextColor = Ink,
                    CodeBackground = Border, RuleColor = Hover, LinkColor = Accent
                },
                Markdown = text
            });
            document.LinkActivated = target =>
            {
                if (target.StartsWith('#') && headings.TryGetValue(target[1..], out var step))
                {
                    step.IsExpanded = true;
                    guideToReveal = step;
                    InvalidateArrange();
                }
                else if (target.StartsWith('#'))
                    page.EnumerateDepthFirst().OfType<UiMarkdownNode>().Any(block => block.ScrollToHeading(target));
                else if (GalleryCatalog.Demos.Any(entry => entry.Id == target))
                    select(target);
                else if (demo.Lesson.ResolveLink(target) is { Scheme: "http" or "https" } url)
                    _ = app.Interaction.OpenUrlAsync(url);
            };
        }

        private void AddSource(UiNode parent, GallerySnippet snippet)
        {
            var section = Disclosure(parent, $"源码    /    {snippet.TypeName}", false);
            section.ExpandedChanged += (_, open) =>
            {
                if (open && section.Content.Children.Count == 0)
                    AddCode(section.Content, snippet);
            };
        }

        private void AddCode(UiNode parent, GallerySnippet snippet)
        {
            const float headerHeight = 43;
            const float scrollbar = ScrollbarWidth;
            var panel = Panel(parent);
            int lines = 1 + snippet.Code.Count(character => character == '\n');
            float codeHeight = Math.Clamp(lines * detailFont.GetLineSpacing() + 20, 55, 270);
            panel.Layout = new UiLayoutSpec { Height = headerHeight + codeHeight + scrollbar + 1 };
            var header = panel.Add(new UiPanelNode { FillColor = Selection, Layout = UiLayoutSpec.Top(1, 1, 1, 42) });
            Label(header, snippet.TypeName, detailFont, Ink, UiLayoutSpec.Stretch(11, 0, 90, 0));
            var copy = Button(header, "复制", UiLayoutSpec.TopRight(8, 6, 72, 30), () => { });
            copy.Activated = context => { _ = CopyCode(copy, snippet.Code); };
            var source = Scroll(panel, UiLayoutSpec.Stretch(1, headerHeight, scrollbar + 1, scrollbar + 1));
            source.FillColor = Inset;
            var code = Label(source, snippet.Code, detailFont, Ink, new UiLayoutSpec());
            code.Padding = new UiThickness(10);
            code.Trimming = TextTrimming.None;
            code.VerticalAlignment = UiVerticalAlignment.Top;
            AddScrollBar(panel, source, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = scrollbar,
                Margin = new UiThickness(0, headerHeight, 1, scrollbar + 1), HorizontalAlignment = UiHorizontalAlignment.Right
            });
            AddScrollBar(panel, source, UiOrientation.Horizontal, UiLayoutSpec.Bottom(1, 1, scrollbar + 1, scrollbar));
        }

        internal void ClearPreviews()
        {
            if (Preview is { } preview)
            {
                preview.Content.ClearChildren();
                preview.Error.Visible = false;
            }
            recentEvents.Clear();
            if (events != null)
            {
                events.Visible = false;
                events.IsExpanded = false;
            }
        }

        internal void ShowError(string error)
        {
            if (Preview is { } preview)
            {
                preview.Error.Text = $"演示加载失败\n{error}";
                preview.Error.Visible = true;
            }
            Report("演示加载失败", error);
        }

        internal void Report(string control, string value)
        {
            if (eventLog == null)
                return;
            events.Visible = true;
            recentEvents.Enqueue($"{control} · {value}");
            if (recentEvents.Count > 5)
                recentEvents.Dequeue();
            if (events.IsExpanded) RefreshEventLog();
        }

        private void RefreshEventLog() => eventLog.Text = string.Join("\n", recentEvents.Reverse());

        private void Filter(string query)
        {
            searchQuery = query;
            filtering = previewsOnly || query.Length > 0;
            foreach (var category in categories.Values)
                category.Visible = false;

            int matchesCount = 0;
            foreach (GalleryDemo demo in GalleryCatalog.Demos)
            {
                bool matches = (!previewsOnly || demo.Lesson.HasPreview) && (demo.Group.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Snippets.Any(snippet => snippet.TypeName.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                    SearchDocument(demo, query));
                navigation[demo.Id].Visible = matches;
                if (matches)
                {
                    foreach (string group in demo.Categories)
                        categories[group].Visible = true;
                    matchesCount++;
                }
            }

            foreach (var (group, category) in categories)
                category.IsExpanded = filtering ? category.Visible : expandedGroups.Contains(group);

            resultCount.Text = filtering ? $"找到 {matchesCount} 课" : $"全部 {matchesCount} 课";
            emptyCatalog.Visible = matchesCount == 0;
            catalogItemToReveal = null;
            catalogScroll.ScrollToTop();
        }

        private bool SearchDocument(GalleryDemo demo, string query)
        {
            if (!searchText.TryGetValue(demo.Id, out string text))
                searchText.Add(demo.Id, text = demo.Lesson.Read());
            return text.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        private void SelectInCatalog(GalleryDemo demo)
        {
            if (activeDemo != null)
            {
                foreach (string group in activeDemo.Categories)
                    categories[group].Header.NormalColor = Surface;
                navigation[activeDemo.Id].NormalColor = Surface;
                navigation[activeDemo.Id].TextColor = Ink;
            }

            activeDemo = demo;
            homeButton.NormalColor = demo == null ? Selection : Surface;
            homeButton.TextColor = demo == null ? Accent : Ink;
            if (demo == null)
            {
                catalogItemToReveal = homeButton;
                return;
            }

            foreach (string group in demo.Categories)
            {
                var category = categories[group];
                category.Header.NormalColor = Selection;
                expandedGroups.Add(group);
                if (category.Visible)
                    category.IsExpanded = true;
            }

            UiButtonNode button = navigation[demo.Id];
            button.NormalColor = Selection;
            button.TextColor = Accent;
            catalogItemToReveal = button.Visible ? button : null;
        }

        private UiExpanderNode AddCategory(UiStackPanelNode parent, string path, string name, bool chapter)
        {
            var section = parent.Add(new UiExpanderNode
            {
                Title = name, Font = chapter ? detailFont : bodyFont, IsExpanded = false, Spacing = 2,
                Padding = chapter ? new UiThickness(8, 0, 0, 0) : UiThickness.Zero
            });
            section.Header.Layout = new UiLayoutSpec { Height = chapter ? 32 : 36 };
            section.Header.Padding = new UiThickness(24, 0, 4, 0);
            section.Header.TextAlignment = UiHorizontalAlignment.Left;
            section.Header.TextColor = Ink;
            section.Header.NormalColor = Surface;
            section.Header.HoverColor = Hover;
            section.Header.PressedColor = Border;
            section.Header.FocusColor = Accent;
            section.Header.Activated = _ =>
            {
                if (filtering)
                    return;
                if (section.IsExpanded)
                    expandedGroups.Add(path);
                else
                    expandedGroups.Remove(path);
            };
            section.Content.Spacing = 2;
            categories.Add(path, section);
            return section;
        }

        protected override void ArrangeChildren()
        {
            base.ArrangeChildren();
            if (guideToReveal != null)
            {
                workspace.SetScrollOffset(0, page.RootToLocal(guideToReveal.LocalToRoot(UiPoint.Zero)).Y);
                guideToReveal = null;
            }
            if (catalogItemToReveal is { } button)
            {
                catalogItemToReveal = null;
                catalogScroll.BringIntoView(button);
            }
        }

        private async Task CopyCode(UiButtonNode button, string code)
        {
            if (!button.Enabled)
                return;
            button.Enabled = false;
            button.Text = "复制中";
            bool accepted = false;
            try
            {
                if (Services?.TextInput is IAsyncClipboardHandler clipboard)
                    accepted = await clipboard.TrySetClipboardTextAsync(code);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            button.Text = accepted ? "已复制" : "复制失败";
            button.Enabled = true;
        }

        private static UiPanelNode Panel(UiNode parent) => parent.Add(new UiPanelNode
        {
            FillColor = Surface, BorderColor = Border, DrawBorder = true
        });

        private static UiStackPanelNode Column(UiNode parent) => parent.Add(new UiStackPanelNode
        {
            Orientation = UiOrientation.Vertical, HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
            Spacing = 3, Layout = new UiLayoutSpec { AnchorMax = new(1, 0) }
        });

        private UiButtonNode Button(UiNode parent, string text, UiLayoutSpec layout, Action activate) =>
            ActionButton(parent, text, detailFont, layout, activate);

        private UiHyperlinkNode Link(UiNode parent, string text, UiLayoutSpec layout, Uri url, GalleryApp app) => parent.Add(new UiHyperlinkNode
        {
            Text = text, Font = detailFont, Layout = layout, TextColor = Ink,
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
                TrackColor = Inset, ThumbColor = Border, Visible = false
            });
            view.ScrollChanged += _ => bar.Visible = orientation == UiOrientation.Vertical
                ? view.ContentSize.Height > view.ViewportSize.Height
                : view.ContentSize.Width > view.ViewportSize.Width;
        }
    }
}
