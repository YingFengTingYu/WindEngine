namespace WindEngine.Samples.UiGallery
{
    internal sealed record GalleryDemo(string Id, string Group, string Title, string Description, string Hint, string[] Types, string Code);

    internal static class GalleryCatalog
    {
        internal static readonly string[] Groups = ["基础输入", "布局与数据", "显示与交互"];

        internal static readonly GalleryDemo[] Demos =
        [
            new("feedback", "显示与交互", "状态反馈",
                "加载指示、页面内提示和局内通知。", "点「开始加载」观察进度变化，或触发 Toast 和警告提示。",
                ["UiProgressBarNode", "UiProgressRingNode", "UiInfoBarNode", "UiToastLayerNode", "UiSeparatorNode"],
                """
                var progress = page.Add(new UiProgressBarNode());
                progress.Value = 0.35f;
                var waiting = page.Add(new UiProgressBarNode
                {
                    IsIndeterminate = true
                });
                var toast = page.Add(new UiToastLayerNode { Font = font });
                toast.Show("设置已保存", UiNoticeKind.Success);
                """),
            new("buttons", "基础输入", "按钮与选择",
                "普通按钮、布尔选项与互斥单选。", "点击按钮和选项，或用 Tab、方向键与确认键操作。",
                ["UiButtonNode", "UiToggleNode", "UiCheckboxNode", "UiRadioGroupNode"],
                """
                var button = page.Add(new UiButtonNode { Text = "应用", Font = font });
                button.Activated = _ => ApplySettings();

                var radio = page.Add(new UiRadioGroupNode { Font = font });
                radio.AddOption("性能优先");
                radio.AddOption("画质优先");
                radio.SelectionChanged += (_, index) => SetQuality(index);
                """),
            new("editing", "基础输入", "文本与数值输入",
                "单行、多行编辑和可联动的数值控件。", "长按或右键打开编辑菜单，也可直接输入后按 Enter。",
                ["UiTextInputNode", "UiNumericInputNode", "UiSliderNode"],
                """
                var input = page.Add(new UiTextInputNode
                {
                    Font = font, Multiline = true
                });
                var number = page.Add(new UiNumericInputNode { Font = font });
                number.SetRange(0, 100);
                number.Step = 5;
                number.ValueChanged += (_, value) => SetVolume(value);
                """),
            new("choices", "基础输入", "下拉选择",
                "固定选项和支持输入过滤的候选项。", "打开右边的下拉框，输入 gold 过滤资源。",
                ["UiComboBoxNode", "UiSearchComboBoxNode", "UiPopupLayerNode"],
                """
                var box = page.Add(new UiSearchComboBoxNode
                {
                    Font = font,
                    SearchPlaceholder = "搜索资源"
                });
                box.SetItems(["icon_gold", "icon_silver"]);
                box.SelectionChanged += (_, index) => SelectAsset(index);
                page.Add(new UiPopupLayerNode());
                """),
            new("lists", "布局与数据", "列表与滚动",
                "普通列表、两千条记录的虚拟列表和可拖动滚动条。", "滚动中间列表，或拖动右侧滚动条查看后面的记录。",
                ["UiListNode", "UiVirtualListNode", "UiScrollViewNode", "UiScrollbarNode"],
                """
                var list = page.Add(new UiVirtualListNode());
                list.SetItems(2000, (row, index) =>
                {
                    row.Font = font;
                    row.Text = $"资源 {index + 1:0000}";
                });
                var bar = page.Add(new UiScrollbarNode { BoundScrollView = list });
                """),
            new("data", "布局与数据", "树形与表格",
                "分层目录和带固定表头的虚拟数据表。", "点击目录分支展开，或点击「大小 KB」表头切换排序。",
                ["UiTreeViewNode", "UiDataGridNode"],
                """
                tree.SetItems([
                    new UiTreeItem("root", "资源", [new("maps", "关卡")])
                ]);
                grid.SetItems([
                    new UiDataGridColumn("资源名称",
                        i => names[i], (a, b) => string.CompareOrdinal(names[a], names[b]))
                ], names.Length);
                """),
            new("layout", "布局与数据", "分栏与布局",
                "拖动分隔条，让网格与流式容器重新排布。", "拖动画布中的竖线调整两栏，再试试展开面板或读取安全区。",
                ["UiPanelNode", "UiSplitViewNode", "UiGridPanelNode", "UiWrapPanelNode", "UiStackPanelNode", "UiExpanderNode", "UiSafeAreaNode"],
                """
                var safe = page.Add(new UiSafeAreaNode());
                var split = safe.Add(new UiSplitViewNode { Ratio = 0.52f });
                split.FirstPane.Add(new UiGridPanelNode
                {
                    Columns = 0, MinimumColumnWidth = 86
                });
                split.SecondPane.Add(new UiExpanderNode { Title = "更多信息", Font = font });
                """),
            new("overlays", "显示与交互", "弹层与菜单",
                "锚点工具提示、上下文菜单和模态对话框。", "悬停、右键或触摸长按试试。对话框标题栏可以拖动。",
                ["UiToolTipNode", "UiContextMenu", "UiPopupLayerNode", "UiModalLayerNode", "UiDialogNode"],
                """
                page.Add(new UiPopupLayerNode());
                button.ToolTip = new UiToolTipNode { Text = "打开详情", Font = font };
                var menu = new UiContextMenu { Font = font };
                menu.AddItem("查看详情", _ => OpenDetails());
                button.ContextMenu = menu;
                modal.PushModal(router, dialog);
                """),
            new("tabs", "显示与交互", "标签页与焦点",
                "切换页面，体验焦点范围和页内状态保留。", "修改「主显示器」，切换页签后再回来检查输入状态。",
                ["UiTabViewNode", "UiFocusScopeNode"],
                """
                var tabs = page.Add(new UiTabViewNode { Font = font });
                var settings = new UiFocusScopeNode { Layout = UiLayoutSpec.Fill() };
                settings.DefaultFocus = settings.Add(new UiTextInputNode { Font = font });
                tabs.AddTab("显示", settings);
                tabs.AddTab("输入", inputPage);
                """),
            new("text", "显示与交互", "文本与 Markdown",
                "原生文本、可激活链接和可选取的 Markdown 内容。", "点击链接，或选择 Markdown 文本后按 Ctrl+C。",
                ["UiLabelNode", "UiTextNode", "UiHyperlinkNode", "UiMarkdownNode"],
                """
                var help = scroll.Add(new UiMarkdownNode
                {
                    Font = font,
                    Markdown = "## 帮助\n\n查看[键位](settings:input)。",
                    LinkActivated = target => OpenPage(target)
                });
                """),
            new("media", "显示与交互", "图像与视频",
                "可点击纹理、九宫格边框和解码后绘入画布的视频。", "点击纹理触发事件，或用下方按钮播放、暂停和重置视频。",
                ["UiImageNode", "UiNineSlicePanelNode", "UiVideoNode"],
                """
                var image = page.Add(new UiImageNode { Image = texture });
                var panel = page.Add(new UiNineSlicePanelNode
                {
                    Image = frameTexture,
                    ImageSlice = new UiThickness(5)
                });
                page.Add(new UiVideoNode { Player = Videos.Open(clip) });
                """),
            new("drag", "显示与交互", "物品拖放",
                "同一 UI 根内的拾取、放下和目标高亮。", "把治疗药剂拖到另一个槽位。键盘和手柄也可用确认键拾取与放下。",
                ["UiDragDropBehavior", "UiButtonNode"],
                """
                source.DragDrop = new UiDragDropBehavior
                {
                    CreatePayload = () => item
                };
                target.DragDrop = new UiDragDropBehavior
                {
                    CanDrop = drop => CanEquip(drop.Payload),
                    Dropped = drop => Equip(drop.Payload)
                };
                """),
        ];

        internal static GalleryDemo Find(string id) => Demos.FirstOrDefault(demo => demo.Id == id) ?? Demos[0];
    }
}
