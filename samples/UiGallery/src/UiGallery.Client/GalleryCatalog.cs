using WindEngine.Text.Vertical;
using System.Text;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;

namespace WindEngine.Samples.UiGallery
{
    internal sealed record GallerySnippet(string TypeName, string Code)
    {
        internal string Name => TypeName.StartsWith("Ui", StringComparison.Ordinal) ? TypeName[2..] : TypeName;
    }

    internal sealed record GalleryDemo(string Id, string Group, string Title, string Description, string Hint, GallerySnippet[] Snippets,
        GalleryLesson Lesson = null)
    {
        internal IEnumerable<string> Categories
        {
            get
            {
                int separator = Group.IndexOf('/');
                if (separator >= 0)
                    yield return Group[..separator];
                yield return Group;
            }
        }
    }

    internal static class GalleryCatalog
    {
        internal const string HomeId = "home";

        internal static readonly string[] Groups = GalleryLesson.Groups;

        internal static readonly GalleryDemo[] Demos =
        [
            .. GalleryLesson.CreateCatalog(),
            .. Controls.Select(demo => demo with { Lesson = new($"Lessons/{demo.Id}.md", true, FixedPreview: true) })
        ];

        private static GalleryDemo[] Controls =>
        [
            new("feedback", "UI/状态与反馈", "状态反馈",
                "加载指示、页面内提示和局内通知。", "点「开始加载」观察进度变化，或触发 Toast 和警告提示。",
            [
                new(nameof(UiProgressBarNode), """
                var progress = page.Add(new UiProgressBarNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 12),
                    Value = 0.35f
                });
                var loading = page.Add(new UiProgressBarNode
                {
                    Layout = UiLayoutSpec.Top(0, 24, 0, 12),
                    IsIndeterminate = true
                });
                """),
                new(nameof(UiProgressRingNode), """
                page.Add(new UiProgressRingNode
                {
                    Layout = UiLayoutSpec.Size(40, 40),
                    AccessibleName = "正在连接"
                });
                """),
                new(nameof(UiInfoBarNode), """
                var notice = page.Add(new UiInfoBarNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 56),
                    Font = font,
                    Text = "设置已保存",
                    Kind = UiNoticeKind.Success
                });
                notice.DismissButton.Visible = true;
                """),
                new(nameof(UiToastLayerNode), """
                var toast = page.Add(new UiToastLayerNode
                {
                    Font = font
                });
                toast.Show("设置已保存", UiNoticeKind.Success);
                """),
                new(nameof(UiSeparatorNode), """
                page.Add(new UiSeparatorNode
                {
                    Layout = UiLayoutSpec.Size(1, 96),
                    Orientation = UiOrientation.Vertical,
                    LineColor = new Color(48, 64, 85)
                });
                """)
            ]),
            new("buttons", "UI/按钮与输入", "按钮与选择",
                "普通按钮、布尔选项与互斥单选。", "点击按钮和选项，或用 Tab、方向键与确认键操作。",
            [
                new(nameof(UiButtonNode), """
                var button = page.Add(new UiButtonNode
                {
                    Text = "应用",
                    Font = font,
                    Layout = UiLayoutSpec.Size(120, 40)
                });
                button.Activated = _ => Console.WriteLine("已应用");
                """),
                new(nameof(UiToggleNode), """
                var toggle = page.Add(new UiToggleNode
                {
                    Text = "背景音乐",
                    Font = font
                });
                toggle.CheckedChanged = (_, on) =>
                    Console.WriteLine(on ? "已开启" : "已关闭");
                """),
                new(nameof(UiCheckboxNode), """
                var check = page.Add(new UiCheckboxNode
                {
                    Text = "显示帧率",
                    Font = font
                });
                check.SetChecked(true, notify: false);
                check.CheckedChanged = (_, enabled) =>
                    Console.WriteLine(enabled);
                """),
                new(nameof(UiRadioGroupNode), """
                var radio = page.Add(new UiRadioGroupNode
                {
                    Font = font,
                    Orientation = UiOrientation.Vertical,
                    Spacing = 8
                });
                radio.AddOption("性能优先");
                radio.AddOption("画质优先");
                radio.SelectedIndex = 0;
                radio.SelectionChanged += (_, index) =>
                    Console.WriteLine(index);
                """)
            ]),
            new("editing", "UI/文字与 Markdown", "文本与数值输入",
                "单行、多行编辑、软键盘避让（DockAboveKeyboard）和数值联动。", "长按或右键打开编辑菜单，也可直接输入后按 Enter。",
            [
                new(nameof(UiTextInputNode), """
                var name = page.Add(new UiTextInputNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 40),
                    Font = font,
                    Placeholder = "玩家名称"
                });
                name.Submitted += (_, value) => Console.WriteLine(value);

                var notes = page.Add(new UiTextInputNode
                {
                    Layout = UiLayoutSpec.Top(0, 48, 0, 96),
                    Font = font,
                    Multiline = true,
                    Placeholder = "备注"
                });
                notes.TextChanged += (_, value) =>
                    Console.WriteLine(value.Length);
                """),
                new(nameof(UiNumericInputNode), """
                var number = page.Add(new UiNumericInputNode
                {
                    Font = font,
                    Step = 5
                });
                number.SetRange(0, 100);
                number.Value = 60;
                number.ValueChanged += (_, value) =>
                    Console.WriteLine($"音量：{value}%");
                """),
                new(nameof(UiSliderNode), """
                var slider = page.Add(new UiSliderNode
                {
                    Layout = UiLayoutSpec.Absolute(0, 48, 260, 40),
                    Maximum = 100,
                    Step = 5,
                    Value = 60
                });
                // 与前一段的 number 共用 0 到 100 的范围。
                number.ValueChanged += (_, value) => slider.SetValue((double)value, false);
                slider.ValueChanged = (_, value) => number.Value = (decimal)value;
                """)
            ]),
            new("choices", "UI/按钮与输入", "下拉选择",
                "固定选项和支持输入过滤的候选项。", "打开右边的下拉框，输入 gold 过滤资源。",
            [
                new(nameof(UiComboBoxNode), """
                var box = page.Add(new UiComboBoxNode
                {
                    Layout = UiLayoutSpec.Size(220, 40),
                    Font = font,
                    PopupLayer = page.Add(new UiPopupLayerNode())
                });
                box.SetItems(["窗口", "无边框窗口", "全屏"], 0);
                box.SelectionChanged += (_, index) =>
                    Console.WriteLine(box.SelectedText);
                """),
                new(nameof(UiSearchComboBoxNode), """
                var box = page.Add(new UiSearchComboBoxNode
                {
                    Layout = UiLayoutSpec.Size(240, 40),
                    Font = font,
                    Placeholder = "选择资源",
                    SearchPlaceholder = "搜索资源",
                    PopupLayer = page.Add(new UiPopupLayerNode())
                });
                box.SetItems(["icon_silver", "icon_gold"]);
                box.SelectionChanged += (_, index) =>
                    Console.WriteLine(box.SelectedText);
                """),
                new(nameof(UiPopupLayerNode), """
                // 两个下拉框共用页面上的一个弹层。
                var popup = page.Add(new UiPopupLayerNode());
                var mode = page.Add(new UiComboBoxNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 40),
                    Font = font,
                    PopupLayer = popup
                });
                mode.SetItems(["窗口", "全屏"], 0);
                var asset = page.Add(new UiSearchComboBoxNode
                {
                    Layout = UiLayoutSpec.Top(0, 48, 0, 40),
                    Font = font,
                    PopupLayer = popup
                });
                asset.SetItems(["icon_gold", "icon_silver"], 0);
                """)
            ]),
            new("lists", "UI/列表与数据", "列表与滚动",
                "普通列表、两千条记录的虚拟列表和可拖动滚动条。", "滚动中间列表，或拖动右侧滚动条查看后面的记录。",
            [
                new(nameof(UiListNode), """
                var list = page.Add(new UiListNode
                {
                    Layout = UiLayoutSpec.Size(220, 180)
                });
                list.AddTextItem("训练场", font, null);
                list.AddTextItem("装备室", font, null);
                list.SelectionChanged += (_, index) =>
                    Console.WriteLine(index);
                """),
                new(nameof(UiVirtualListNode), """
                var list = page.Add(new UiVirtualListNode
                {
                    Layout = UiLayoutSpec.Size(220, 240),
                    ItemHeight = 36
                });
                list.SetItems(2000, (row, index) =>
                {
                    row.Font = font;
                    row.Text = $"资源 {index + 1:0000}";
                });
                """),
                new(nameof(UiScrollViewNode), """
                var scroll = page.Add(new UiScrollViewNode
                {
                    Layout = UiLayoutSpec.Size(220, 180)
                });
                var content = scroll.Add(new UiStackPanelNode
                {
                    Orientation = UiOrientation.Vertical
                });
                for (int i = 1; i <= 24; i++)
                    content.Add(new UiLabelNode
                    {
                        Text = $"记录 {i:00}",
                        Font = font,
                        Layout = new UiLayoutSpec { Height = 32 }
                    });
                """),
                new(nameof(UiScrollbarNode), """
                // scroll 是页面上已有的滚动容器。
                page.Add(new UiScrollbarNode
                {
                    Layout = UiLayoutSpec.TopRight(0, 0, 12, 180),
                    Orientation = UiOrientation.Vertical,
                    BoundScrollView = scroll
                });
                """)
            ]),
            new("data", "UI/列表与数据", "树形与表格",
                "分层目录和带固定表头的虚拟数据表。", "点击目录分支展开，或点击「大小 KB」表头切换排序。",
            [
                new(nameof(UiTreeViewNode), """
                var tree = page.Add(new UiTreeViewNode
                {
                    Layout = UiLayoutSpec.Fill(),
                    Font = font
                });
                tree.SetItems([
                    new UiTreeItem("root", "资源", [
                        new UiTreeItem("maps", "关卡")
                    ])
                ]);
                tree.SetExpanded("root", true);
                """),
                new(nameof(UiDataGridNode), """
                var grid = page.Add(new UiDataGridNode
                {
                    Layout = UiLayoutSpec.Fill(),
                    Font = font
                });
                string[] names = ["森林", "装备室"];
                grid.SetItems([
                    new UiDataGridColumn("资源名称", i => names[i],
                        (a, b) => string.CompareOrdinal(names[a], names[b]))
                ], names.Length);
                """)
            ]),
            new("layout", "UI/布局", "分栏与布局",
                "拖动分隔条，让网格与流式容器重新排布。", "拖动画布中的竖线调整两栏，再试试展开面板或读取安全区。",
            [
                new(nameof(UiSplitViewNode), """
                var split = page.Add(new UiSplitViewNode
                {
                    Layout = UiLayoutSpec.Fill(),
                    FirstMinimumSize = 160,
                    SecondMinimumSize = 160,
                    Ratio = 0.52f
                });
                split.FirstPane.FillColor = new Color(32, 38, 48);
                split.SecondPane.FillColor = new Color(42, 54, 70);
                split.RatioChanged += (_, ratio) =>
                    Console.WriteLine($"左栏：{ratio:P0}");
                """),
                new(nameof(UiGridPanelNode), """
                var grid = page.Add(new UiGridPanelNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 120),
                    Columns = 0,
                    MinimumColumnWidth = 90,
                    ColumnSpacing = 8,
                    RowSpacing = 8
                });
                foreach (string name in new[] { "图像", "音频", "字体" })
                    grid.Add(new UiButtonNode
                    {
                        Font = font,
                        Text = name,
                        Layout = new UiLayoutSpec { Height = 36 }
                    });
                """),
                new(nameof(UiWrapPanelNode), """
                var wrap = page.Add(new UiWrapPanelNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 120),
                    ColumnSpacing = 8,
                    RowSpacing = 8
                });
                foreach (string name in new[] { "键盘", "触摸屏", "手柄" })
                    wrap.Add(new UiButtonNode { Font = font, Text = name });
                """),
                new(nameof(UiStackPanelNode), """
                var stack = page.Add(new UiStackPanelNode
                {
                    Layout = UiLayoutSpec.Top(0, 0, 0, 120),
                    Orientation = UiOrientation.Vertical,
                    HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
                    Spacing = 8
                });
                stack.Add(new UiLabelNode { Font = font, Text = "第一行" });
                stack.Add(new UiLabelNode { Font = font, Text = "第二行" });
                """),
                new(nameof(UiExpanderNode), """
                var details = page.Add(new UiExpanderNode
                {
                    Title = "更多布局信息",
                    Font = font,
                    IsExpanded = false
                });
                details.Content.Add(new UiLabelNode
                {
                    Font = font,
                    Text = "拖动分隔条改变两栏宽度。"
                });
                """),
                new(nameof(UiSafeAreaNode), """
                var safe = page.Add(new UiSafeAreaNode());
                safe.Add(new UiLabelNode
                {
                    Layout = UiLayoutSpec.Top(12, 12, 12, 32),
                    Font = font,
                    Text = "此标题会避开窗口安全区外缘"
                });
                // 布局完成后，可以用 safe.ContentBounds 读取可用区域。
                """),
                new(nameof(UiPanelNode), """
                var panel = page.Add(new UiPanelNode
                {
                    Layout = UiLayoutSpec.Size(260, 96),
                    FillColor = new Color(32, 38, 48),
                    BorderColor = new Color(50, 66, 84),
                    DrawBorder = true
                });
                panel.Add(new UiLabelNode { Font = font, Text = "面板内容" });
                """)
            ]),
            new("overlays", "UI/弹层与菜单", "弹层与菜单",
                "锚点工具提示、上下文菜单和模态对话框。", "悬停、右键或触摸长按试试。对话框标题栏可以拖动。",
            [
                new(nameof(UiToolTipNode), """
                // button 是页面上已有的锚点按钮。
                page.Add(new UiPopupLayerNode());
                button.ToolTip = new UiToolTipNode
                {
                    Text = "打开详情",
                    Font = font
                };
                """),
                new(nameof(UiContextMenu), """
                // button 是页面上已有的锚点按钮。
                var menu = new UiContextMenu
                {
                    Font = font,
                    PopupLayer = page.Add(new UiPopupLayerNode())
                };
                menu.AddItem("查看详情", _ => Console.WriteLine("已打开"));
                button.ContextMenu = menu;
                button.Activated = action =>
                    menu.Open(action.InputRouter, button);
                """),
                new(nameof(UiDialogNode), """
                // button 是页面上已有的「打开对话框」按钮。
                var modal = page.Add(new UiModalLayerNode { ZIndex = 1 });
                button.Activated = action =>
                {
                    var dialog = new UiDialogNode
                    {
                        Layout = UiLayoutSpec.Center(300, 160),
                        Title = "应用设置？",
                        DragRegionHeight = 44,
                        FillColor = new Color(32, 38, 48)
                    };
                    dialog.Add(new UiLabelNode
                    {
                        Layout = UiLayoutSpec.Top(12, 0, 12, 44),
                        Font = font,
                        Text = dialog.Title
                    });
                    dialog.DefaultFocus = dialog.Add(new UiButtonNode
                    {
                        Layout = UiLayoutSpec.BottomRight(12, 12, 96, 36),
                        Text = "关闭",
                        Font = font,
                        Activated = _ => modal.PopTopModal(action.InputRouter)
                    });
                    modal.PushModal(action.InputRouter, dialog);
                };
                """),
                new(nameof(UiPopupLayerNode), """
                // button 是页面上已有的锚点按钮。
                var popup = page.Add(new UiPopupLayerNode());
                button.Activated = action =>
                {
                    var close = new UiButtonNode
                    {
                        Text = "关闭浮层",
                        Font = font,
                        Activated = _ => popup.Close()
                    };
                    popup.Show(action.InputRouter, button,
                        close, new UiSize(160, 40));
                };
                """),
                new(nameof(UiModalLayerNode), """
                // button 是页面上已有的「打开弹窗」按钮。
                var modal = page.Add(new UiModalLayerNode { ZIndex = 1 });
                button.Activated = action =>
                {
                    var close = new UiButtonNode
                    {
                        Layout = UiLayoutSpec.Center(180, 48),
                        Text = "关闭弹窗",
                        Font = font,
                        Activated = _ => modal.PopTopModal(action.InputRouter)
                    };
                    modal.PushModal(action.InputRouter, close);
                };
                """)
            ]),
            new("tabs", "UI/导航", "标签页与焦点",
                "切换页面，体验焦点范围和页内状态保留。", "修改「主显示器」，切换页签后再回来检查输入状态。",
            [
                new(nameof(UiTabViewNode), """
                var tabs = page.Add(new UiTabViewNode { Font = font });
                tabs.AddTab("显示", new UiLabelNode
                {
                    Layout = UiLayoutSpec.Top(12, 0, 12, 36),
                    Text = "显示设置",
                    Font = font
                });
                tabs.AddTab("输入", new UiLabelNode
                {
                    Layout = UiLayoutSpec.Top(12, 0, 12, 36),
                    Text = "输入设置",
                    Font = font
                });
                """),
                new(nameof(UiFocusScopeNode), """
                var tabs = page.Add(new UiTabViewNode { Font = font });
                var settings = new UiFocusScopeNode
                {
                    Layout = UiLayoutSpec.Fill()
                };
                settings.DefaultFocus = settings.Add(new UiTextInputNode
                {
                    Layout = UiLayoutSpec.Top(12, 12, 12, 40),
                    Font = font,
                    Text = "主显示器"
                });
                tabs.AddTab("显示", settings);
                """)
            ]),
            new("text", "UI/文字与 Markdown", "Unicode 文本与排版",
                "用默认字体查看不同文字、组合字素、变体选择符、双向文本和竖排。", "滚动查看样例。在编辑框里用方向键、退格或鼠标试试字素边界。",
            [
                new(nameof(UiTextNode), """
                page.Add(new UiTextNode
                {
                    Text = "👩‍💻  👍🏽  🇨🇳  1️⃣",
                    Font = font,
                    TextColor = Color.White
                });
                """),
                new(nameof(UiLabelNode), """
                page.Add(new UiLabelNode
                {
                    Layout = UiLayoutSpec.Size(220, 160),
                    Text = "中文、かな。\n縦書き・ABC",
                    Font = font,
                    Wrapping = UiTextWrapping.Wrap,
                    VerticalColumns = VerticalColumnOrder.RightToLeft
                });
                """),
                new(nameof(UiHyperlinkNode), """
                var link = page.Add(new UiHyperlinkNode
                {
                    Text = "打开 Markdown 演示",
                    Font = font
                });
                link.Activated = _ => Console.WriteLine("链接已激活");
                """),
                new(nameof(UiTextInputNode), """
                var editor = page.Add(new UiTextInputNode
                {
                    Layout = UiLayoutSpec.Size(320, 104),
                    Font = font,
                    Multiline = true,
                    Text = "A👩‍💻B  e\u0301  🇨🇳\nעברית (42) ABC"
                });
                editor.TextChanged += (_, text) =>
                    Console.WriteLine($"UTF-16 长度：{text.Length}");
                """)
            ]),
            new("markdown", "UI/文字与 Markdown", "Markdown 阅读器",
                "在一份关卡笔记里查看嵌套结构、图文、导航和复杂文本。", "点击目录链接跳转，或拖选文本后按 Ctrl+C。",
            [
                new(nameof(UiMarkdownNode), """"
                // icon 是已加载的地图图标。
                var scroll = page.Add(new UiScrollViewNode
                {
                    Layout = UiLayoutSpec.Fill()
                });
                var notes = scroll.Add(new UiMarkdownNode
                {
                    Font = font,
                    ResolveImage = source => source == "map-icon" ? icon : null,
                    Markdown = """
                        # 关卡笔记

                        ![关卡图标](map-icon)

                        [查看补给](#补给清单)

                        > **行动提示**：先查看地图。

                        1. 进入遗迹
                           - 检查入口
                           - 标记撤离路线

                        ## 补给清单

                        | 物资 | 数量 |
                        | :--- | ---: |
                        | 药剂 | 2 |
                        """
                });
                notes.LinkActivated = target => notes.ScrollToHeading(target);
                """"),
                new(nameof(UiScrollViewNode), """
                var scroll = page.Add(new UiScrollViewNode
                {
                    Layout = UiLayoutSpec.Fill(),
                    BounceEnabled = false
                });
                scroll.Add(new UiMarkdownNode
                {
                    Font = font,
                    Markdown = "# 关卡笔记\n\n长文会随容器宽度换行。"
                });
                """)
            ]),
            new("media", "UI/图像与媒体", "图像与视频",
                "可点击纹理、九宫格边框和解码后绘入画布的视频。", "点击纹理触发事件，或用下方按钮播放、暂停和重置视频。",
            [
                new(nameof(UiImageNode), """
                // texture 是已加载的图像资源。
                var image = page.Add(new UiImageNode
                {
                    Layout = UiLayoutSpec.Size(128, 128),
                    Image = texture,
                    Clickable = true,
                    AccessibleName = "示例纹理"
                });
                image.Activated = _ => Console.WriteLine("已点击图像");
                """),
                new(nameof(UiNineSlicePanelNode), """
                // frameTexture 是已加载的边框纹理。
                var panel = page.Add(new UiNineSlicePanelNode
                {
                    Layout = UiLayoutSpec.Size(280, 96),
                    Image = frameTexture,
                    ImageSlice = new UiThickness(5),
                    ContentPadding = new UiThickness(12)
                });
                panel.Add(new UiLabelNode
                {
                    Layout = UiLayoutSpec.Fill(),
                    Text = "固定边框，拉伸填充中心",
                    Font = font
                });
                """),
                new(nameof(UiVideoNode), """
                // clip 是 ResourceRef<VideoClip>，videos 是视频服务。
                var player = videos.Open(clip);
                player.IsLooping = true;
                page.Add(new UiVideoNode
                {
                    Layout = UiLayoutSpec.Size(320, 180),
                    Player = player,
                    AutoPlay = false
                });
                player.Play();
                """)
            ]),
            new("drag", "UI/拖放", "物品拖放",
                "同一 UI 根内的拾取、放下和目标高亮。", "把治疗药剂拖到另一个槽位。键盘和手柄也可用确认键拾取与放下。",
            [
                new(nameof(UiDragDropBehavior), """
                // source 和 target 是同一 UI 根下的两个按钮。
                source.Text = "治疗药剂";
                target.Text = "空槽位";
                source.DragDrop = new UiDragDropBehavior
                {
                    CreatePayload = () =>
                        source.Text == "空槽位" ? null : source.Text
                };
                target.DragDrop = new UiDragDropBehavior
                {
                    CanDrop = drop => drop.Payload is string && target.Text == "空槽位",
                    Dropped = drop =>
                    {
                        target.Text = (string)drop.Payload;
                        source.Text = "空槽位";
                    }
                };
                """),
                new(nameof(UiButtonNode), """
                var slot = page.Add(new UiButtonNode
                {
                    Layout = UiLayoutSpec.Size(160, 104),
                    Text = "治疗药剂",
                    Font = font,
                    AccessibleName = "物品槽位一：治疗药剂"
                });
                slot.DragDrop = new UiDragDropBehavior
                {
                    CreatePayload = () => slot.Text
                };
                """)
            ]),
        ];

        internal static readonly string HomeMarkdown = BuildHomeMarkdown();

        private static string BuildHomeMarkdown()
        {
            var markdown = new StringBuilder();
            markdown.AppendLine("# WindEngine 项目教程").AppendLine();
            markdown.AppendLine("第一次来可以先在预览里操作，再把代码复制到 Beacon。带文件路径的代码框给出整份文件，控件和绘制示例是局部片段。");
            markdown.AppendLine().AppendLine("## 从一个练习开始").AppendLine();
            markdown.AppendLine("- **让信标动起来**　[认识引擎](introduction) → [准备环境](development) → [运行 2D 游戏](start-2d) → [理解更新与绘制](game-loop)");
            markdown.AppendLine("- **给信标加界面**　[计数按钮](ui) → [容器布局](layout) → [输入名字](editing) → [保存和读取](storage)");
            markdown.AppendLine("- **画出第一个场景**　[打包 PNG](resources) → [旋转贴图](drawing-2d) → [切到 3D](start-3d) → [导入模型](models)");
            markdown.AppendLine().AppendLine("按名字查找可以用目录搜索，或打开 [DrawingContext API](graphics-api)、[UI 控件索引](ui-api) 和 [平台与发布](platforms)。");
            markdown.AppendLine().AppendLine("**课程目录**").AppendLine();
            markdown.AppendLine(string.Join(" · ", Groups.Select(group => $"[{group}](#{group.ToLowerInvariant()})")));

            foreach (string group in Groups)
            {
                markdown.AppendLine().AppendLine("---").AppendLine();
                markdown.Append("## ").AppendLine(group).AppendLine();
                var lessons = Demos.Where(demo => demo.Categories.Contains(group));
                foreach (var section in lessons.GroupBy(demo => demo.Group))
                {
                    if (section.Key != group)
                        markdown.AppendLine().AppendLine($"### {section.Key[(group.Length + 1)..]}").AppendLine();
                    foreach (GalleryDemo demo in section)
                        markdown.AppendLine($"- **[{demo.Title}]({demo.Id})** · {demo.Description}");
                }
            }

            return markdown.AppendLine().AppendLine("[返回目录顶部](#windengine-项目教程)").ToString();
        }

        internal static GalleryDemo Find(string id) => string.IsNullOrEmpty(id) || id == HomeId
            ? null
            : Demos.FirstOrDefault(demo => demo.Id == id) ?? Demos.First(demo => demo.Id == "feedback");
    }
}
