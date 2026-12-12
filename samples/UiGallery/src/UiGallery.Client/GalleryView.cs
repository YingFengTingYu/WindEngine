using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using System.Text.RegularExpressions;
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
        private static readonly Uri repository = new("https://github.com/YingFengTingYu/WindEngine");

        private readonly Font bodyFont;
        private readonly Font detailFont;
        private readonly Font headingFont;
        private readonly UiPanelNode workspacePane;
        private readonly UiScrollViewNode workspace;
        private readonly UiStackPanelNode page;
        private readonly UiStackPanelNode homePanel;
        private readonly UiPanelNode catalog;
        private readonly UiScrollViewNode catalogScroll;
        private readonly UiButtonNode homeButton;
        private readonly UiButtonNode catalogToggle;
        private readonly UiHyperlinkNode projectLink;
        private readonly UiPanelNode demoHeading;
        private readonly UiLabelNode title;
        private readonly UiButtonNode resetButton;
        private readonly UiLabelNode emptyCatalog;
        private readonly List<PreviewBlock> previews = [];
        private readonly Queue<string> recentEvents = new();
        private UiLabelNode eventLog;
        private float articleWidth;
        private readonly Dictionary<string, UiExpanderNode> categories = [];
        private readonly HashSet<string> expandedGroups = [];
        private readonly Dictionary<string, UiButtonNode> navigation = [];
        private readonly Dictionary<string, string> apiIndexes = new()
        {
            ["graphics-api"] = GalleryLesson.ReadFile("Lessons/graphics-api.md"),
            ["ui-api"] = GalleryLesson.ReadFile("Lessons/ui-api.md")
        };
        private GalleryDemo activeDemo;
        private UiButtonNode catalogItemToReveal;
        private bool filtering;
        private bool catalogOpen;
        private float lastWidth;
        private float lastHeight;
        private static readonly Regex inlineBlock = new(@"^<!-- (preview|code|graphics)(?:: (.+?))? -->$", RegexOptions.Multiline);

        internal sealed record PreviewBlock(UiPanelNode Panel, UiScrollViewNode Scroll, UiPanelNode Content,
            UiLabelNode Error, bool FixedWidth, float HintHeight, GraphicsExample Example);

        internal IReadOnlyList<PreviewBlock> Previews => previews;

        internal GalleryView(GalleryApp app, Action<string> select, Action reset)
        {
            Layout = UiLayoutSpec.Fill();
            bodyFont = app.Fonts.Create(19);
            detailFont = app.Fonts.Create(16);
            headingFont = app.Fonts.Create(23);

            var header = Add(new UiPanelNode { FillColor = surface, Layout = UiLayoutSpec.Top(0, 0, 0, HeaderHeight) });
            Label(header, "WindEngine 项目教程", headingFont, ink, UiLayoutSpec.Top(16, 0, 93, HeaderHeight));
            catalogToggle = Button(header, "目录", UiLayoutSpec.TopRight(12, 8, 68, 40), () =>
            {
                catalogOpen = !catalogOpen;
                Resize(lastWidth, lastHeight);
            });
            projectLink = Link(header, "GitHub", UiLayoutSpec.TopRight(20, 8, 83, 40), repository, app);
            header.Add(new UiSeparatorNode { Layout = UiLayoutSpec.Bottom(0, 0, 0, 1), LineColor = border });

            catalog = Panel(this);
            workspacePane = Add(new UiPanelNode());
            workspace = Scroll(workspacePane, UiLayoutSpec.Stretch(0, 0, ScrollbarWidth, 0));
            AddScrollBar(workspacePane, workspace, UiOrientation.Vertical, new UiLayoutSpec
            {
                AnchorMin = new(1, 0), AnchorMax = new(1, 1), Width = ScrollbarWidth,
                HorizontalAlignment = UiHorizontalAlignment.Right
            });
            page = Column(workspace);
            page.Padding = new UiThickness(12, 0, 12, 24);
            page.Spacing = 14;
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

            Label(catalog, "课程目录", headingFont, ink, UiLayoutSpec.Top(14, 8, 14, 32));
            var filter = catalog.Add(new UiTextInputNode
            {
                AccessibleName = "搜索课程目录", Placeholder = "搜索课程、平台或控件", Font = detailFont,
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
                var lessons = GalleryCatalog.Demos.Where(demo => demo.Categories.Contains(group));
                var section = AddCategory(catalogEntries, group, group, false);
                foreach (var chapter in lessons.GroupBy(demo => demo.Group))
                {
                    var parent = chapter.Key == group ? section : AddCategory(section.Content, chapter.Key, chapter.Key[(group.Length + 1)..], true);
                    foreach (GalleryDemo demo in chapter)
                    {
                        UiButtonNode button = Button(parent.Content, demo.Title, new UiLayoutSpec { Height = 34 }, () => select(demo.Id));
                        button.Font = detailFont;
                        button.NormalColor = surface;
                        button.Padding = new UiThickness(chapter.Key == group ? 27 : 38, 0, 6, 0);
                        button.TextAlignment = UiHorizontalAlignment.Left;
                        navigation.Add(demo.Id, button);
                    }
                }
            }

            emptyCatalog = Label(catalogEntries, "没有找到对应的课程。", bodyFont, muted, new UiLayoutSpec { Height = 44 });
            emptyCatalog.Visible = false;
            filter.TextChanged += (_, query) => Filter(query.Trim());

            demoHeading = new UiPanelNode { Layout = new UiLayoutSpec { Height = 45 } };
            title = Label(demoHeading, "", app.Fonts.Create(28), ink, UiLayoutSpec.Top(0, 0, 0, 45));
            resetButton = Button(demoHeading, "重置演示", UiLayoutSpec.TopRight(0, 3, 92, 38), reset);
        }

        internal void Resize(float width, float height)
        {
            lastWidth = width;
            lastHeight = height;
            float pageWidth = Math.Max(1, Math.Min(1504, width - ScrollbarWidth) - 2 * Gap);
            float pageX = Math.Max(0, (width - ScrollbarWidth - pageWidth) / 2);
            float bodyTop = HeaderHeight + Gap;
            float bodyHeight = Math.Max(0, height - bodyTop - Gap);
            bool compact = pageWidth < 780;
            catalogToggle.Visible = compact;
            catalogToggle.Text = catalogOpen ? "收起" : "目录";
            projectLink.Visible = !compact;
            catalog.Visible = !compact || catalogOpen;
            float catalogWidth = compact ? pageWidth : 216;
            float catalogHeight = compact ? Math.Min(320, bodyHeight * .53f) : bodyHeight;
            float mainX = compact ? 0 : catalogWidth + Gap;
            float mainY = compact && catalogOpen ? catalogHeight + Gap : 0;
            float mainWidth = pageWidth - mainX;
            float mainHeight = Math.Max(0, bodyHeight - mainY);
            catalog.Layout = UiLayoutSpec.Absolute(pageX, bodyTop, catalogWidth, catalogHeight);
            workspacePane.Layout = UiLayoutSpec.Absolute(pageX + mainX, bodyTop + mainY, mainWidth + ScrollbarWidth, mainHeight);

            articleWidth = Math.Min(mainWidth, 1040);
            page.Layout = new UiLayoutSpec { Width = articleWidth, Offset = new((mainWidth - articleWidth) / 2, 0) };
            homePanel.Layout = new UiLayoutSpec { Width = mainWidth, MinHeight = mainHeight };
            homePanel.Padding = new UiThickness(compact ? 14 : 24);
            foreach (var preview in previews)
                SizePreview(preview);
        }

        internal void Show(GalleryApp app, GalleryDemo demo, Action<string> select)
        {
            page.ClearChildren();
            previews.Clear();
            recentEvents.Clear();
            eventLog = null;
            SelectInCatalog(demo);
            catalogOpen = false;
            workspace.ScrollToTop();
            homePanel.Visible = demo == null;
            page.Visible = demo != null;
            if (demo == null)
                return;

            page.Add(demoHeading);
            title.Text = demo.Title;
            resetButton.Visible = demo.Lesson.HasPreview;
            title.Layout = UiLayoutSpec.Top(0, 0, resetButton.Visible ? 98 : 0, 45);

            string markdown = demo.Lesson.Read();
            var lab = GraphicsLab.All.FirstOrDefault(candidate => candidate.Id == demo.Id);
            var remaining = new HashSet<GallerySnippet>(demo.Snippets);
            bool previewAdded = false;
            int position = 0;
            foreach (Match match in inlineBlock.Matches(markdown))
            {
                AddDocument(markdown[position..match.Index]);
                position = match.Index + match.Length;
                string value = match.Groups[2].Value;
                switch (match.Groups[1].Value)
                {
                    case "preview":
                        AddPreview(demo.Lesson.FixedPreview, demo.Hint);
                        previewAdded = true;
                        break;
                    case "code":
                        var names = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                        foreach (var snippet in names.Length == 0 ? demo.Snippets : names.Select(name => demo.Snippets.Single(item => item.TypeName == name)))
                            AddSnippet(snippet);
                        break;
                    case "graphics":
                        foreach (string name in value.Split(',', StringSplitOptions.TrimEntries))
                            AddGraphicsExample(lab.Examples.Single(example => example.Snippet.Name == name));
                        break;
                }
            }
            AddDocument(markdown[position..]);
            if (lab != null)
            {
                foreach (var example in lab.Examples.Where(example => remaining.Contains(example.Snippet)).ToArray())
                    AddGraphicsExample(example);
            }
            else if (demo.Lesson.HasPreview && !previewAdded)
                AddPreview(demo.Lesson.FixedPreview, demo.Hint);
            foreach (var snippet in demo.Snippets)
                AddSnippet(snippet);

            void AddGraphicsExample(GraphicsExample example)
            {
                if (!remaining.Contains(example.Snippet))
                    return;
                AddDocument($"### {example.Snippet.Name}");
                AddPreview(false, "", example);
                AddSnippet(example.Snippet);
            }

            void AddSnippet(GallerySnippet snippet)
            {
                if (remaining.Remove(snippet))
                    AddCode(snippet);
            }

            void AddDocument(string text)
            {
                if (string.IsNullOrWhiteSpace(text))
                    return;
                var document = page.Add(new UiMarkdownNode
                {
                    Style = new UiMarkdownStyle
                    {
                        Font = bodyFont, CodeFont = detailFont, TextColor = ink,
                        CodeBackground = selection, RuleColor = border
                    },
                    Markdown = text.Trim()
                });
                document.LinkActivated = target =>
                {
                    if (target.StartsWith('#'))
                        page.Children.OfType<UiMarkdownNode>().Any(block => block.ScrollToHeading(target));
                    else if (GalleryCatalog.Demos.Any(entry => entry.Id == target))
                        select(target);
                    else if (demo.Lesson.ResolveLink(target) is { Scheme: "http" or "https" } url)
                        _ = app.Interaction.OpenUrlAsync(url);
                };
            }
        }

        private void AddPreview(bool fixedWidth, string hint, GraphicsExample example = null)
        {
            var panel = Panel(page);
            PanelHeading(panel, "交互预览");
            float hintHeight = hint.Length == 0 ? 0 : 56;
            var stage = panel.Add(new UiPanelNode { FillColor = inset, Layout = UiLayoutSpec.Stretch(1, 43, 1, hintHeight + 1) });
            var scroll = Scroll(stage, UiLayoutSpec.Fill());
            scroll.AllowPointerDragScroll = false;
            var content = scroll.Add(new UiPanelNode());
            AddScrollBar(stage, scroll, UiOrientation.Horizontal, UiLayoutSpec.Bottom(0, 0, 0, ScrollbarWidth));
            var error = Label(stage, "", bodyFont, accent, UiLayoutSpec.Stretch(16, 10, 16, 10), wrap: true);
            error.Visible = false;
            if (hintHeight > 0)
                Label(panel, hint, detailFont, muted, UiLayoutSpec.Bottom(12, 4, 12, hintHeight - 8), wrap: true);

            var preview = new PreviewBlock(panel, scroll, content, error, fixedWidth, hintHeight, example);
            previews.Add(preview);
            SizePreview(preview);

            if (example == null)
            {
                var events = page.Add(new UiExpanderNode { Title = "交互记录", Font = detailFont, IsExpanded = false });
                events.Header.Layout = new UiLayoutSpec { Height = 35 };
                eventLog = Label(events.Content, "操作预览后，记录会显示在这里。", detailFont, muted,
                    new UiLayoutSpec { Height = 118 }, wrap: true);
                eventLog.VerticalAlignment = UiVerticalAlignment.Top;
            }
        }

        private void SizePreview(PreviewBlock preview)
        {
            float stageWidth = Math.Max(1, articleWidth - page.Padding.Horizontal - 2);
            float contentWidth = preview.FixedWidth ? PreviewWidth : stageWidth;
            float height = preview.FixedWidth ? PreviewHeight
                : preview.Example == null ? Math.Clamp(stageWidth * .54f, 320, 420)
                : Math.Clamp(stageWidth * .42f, 225, 322);
            float scrollbar = contentWidth > stageWidth ? ScrollbarWidth : 0;
            preview.Panel.Layout = new UiLayoutSpec { Height = 44 + height + scrollbar + preview.HintHeight };
            preview.Scroll.Layout = UiLayoutSpec.Stretch(0, 0, 0, scrollbar);
            preview.Content.Layout = UiLayoutSpec.Absolute(Math.Max(0, (stageWidth - contentWidth) / 2), 0, contentWidth, height);
        }

        private void AddCode(GallerySnippet snippet)
        {
            const float headerHeight = 43;
            const float scrollbar = ScrollbarWidth;
            var panel = Panel(page);
            int lines = 1 + snippet.Code.Count(character => character == '\n');
            float codeHeight = Math.Clamp(lines * detailFont.GetLineSpacing() + 20, 55, 270);
            panel.Layout = new UiLayoutSpec { Height = headerHeight + codeHeight + scrollbar + 1 };
            var header = panel.Add(new UiPanelNode { FillColor = selection, Layout = UiLayoutSpec.Top(1, 1, 1, 42) });
            Label(header, snippet.TypeName, detailFont, ink, UiLayoutSpec.Stretch(11, 0, 90, 0));
            var copy = Button(header, "复制", UiLayoutSpec.TopRight(8, 6, 72, 30), () => { });
            copy.Activated = context => { _ = CopyCode(copy, snippet.Code); };
            var source = Scroll(panel, UiLayoutSpec.Stretch(1, headerHeight, scrollbar + 1, scrollbar + 1));
            source.FillColor = inset;
            var code = Label(source, snippet.Code, detailFont, ink, new UiLayoutSpec());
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
            foreach (var preview in previews)
            {
                preview.Content.ClearChildren();
                preview.Error.Visible = false;
            }
            recentEvents.Clear();
            if (eventLog != null)
                eventLog.Text = "操作预览后，记录会显示在这里。";
        }

        internal void ShowError(string error)
        {
            foreach (var preview in previews)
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
            recentEvents.Enqueue($"{control} · {value}");
            if (recentEvents.Count > 5)
                recentEvents.Dequeue();
            eventLog.Text = string.Join("\n", recentEvents.Reverse());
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
                    demo.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    demo.Snippets.Any(snippet => snippet.TypeName.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                    (apiIndexes.TryGetValue(demo.Id, out string reference) && reference.Contains(query, StringComparison.OrdinalIgnoreCase));
                navigation[demo.Id].Visible = matches;
                if (matches)
                {
                    foreach (string group in demo.Categories)
                        categories[group].Visible = true;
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
                foreach (string group in activeDemo.Categories)
                    categories[group].Header.NormalColor = inset;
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

            foreach (string group in demo.Categories)
            {
                var category = categories[group];
                category.Header.NormalColor = selection;
                expandedGroups.Add(group);
                if (category.Visible)
                    category.IsExpanded = true;
            }

            UiButtonNode button = navigation[demo.Id];
            button.NormalColor = selection;
            button.TextColor = accent;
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

        private UiHyperlinkNode Link(UiNode parent, string text, UiLayoutSpec layout, Uri url, GalleryApp app) => parent.Add(new UiHyperlinkNode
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
