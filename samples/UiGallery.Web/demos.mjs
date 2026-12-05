export const defaultDemo = 'feedback';

export const demos = [
    {
        id: 'feedback', group: '显示与交互', title: '状态反馈',
        description: '加载指示、页面内提示和局内通知。',
        hint: '点「开始加载」观察进度变化，或触发 Toast 和警告提示。',
        types: ['UiProgressBarNode', 'UiProgressRingNode', 'UiInfoBarNode', 'UiToastLayerNode', 'UiSeparatorNode'],
        code: `var progress = page.Add(new UiProgressBarNode());
progress.Value = 0.35f;
var waiting = page.Add(new UiProgressBarNode
{
    IsIndeterminate = true
});
var toast = page.Add(new UiToastLayerNode { Font = font });
toast.Show("设置已保存", UiNoticeKind.Success);`,
    },
    {
        id: 'buttons', group: '基础输入', title: '按钮与选择',
        description: '普通按钮、布尔选项与互斥单选。',
        hint: '点击按钮和选项，或用 Tab、方向键与确认键操作。',
        types: ['UiButtonNode', 'UiToggleNode', 'UiCheckboxNode', 'UiRadioGroupNode'],
        code: `var button = page.Add(new UiButtonNode { Text = "应用", Font = font });
button.Activated = _ => ApplySettings();

var radio = page.Add(new UiRadioGroupNode { Font = font });
radio.AddOption("性能优先");
radio.AddOption("画质优先");
radio.SelectionChanged += (_, index) => SetQuality(index);`,
    },
    {
        id: 'editing', group: '基础输入', title: '文本与数值输入',
        description: '单行、多行编辑和可联动的数值控件。',
        hint: '键入玩家名称并按 Enter，或拖动滑块调整音量。',
        types: ['UiTextInputNode', 'UiNumericInputNode', 'UiSliderNode'],
        code: `var input = page.Add(new UiTextInputNode
{
    Font = font, Multiline = true
});
var number = page.Add(new UiNumericInputNode { Font = font });
number.SetRange(0, 100);
number.Step = 5;
number.ValueChanged += (_, value) => SetVolume(value);`,
    },
    {
        id: 'choices', group: '基础输入', title: '下拉选择',
        description: '固定选项和支持输入过滤的候选项。',
        hint: '打开右边的下拉框，输入 gold 过滤资源。',
        types: ['UiComboBoxNode', 'UiSearchComboBoxNode', 'UiPopupLayerNode'],
        code: `var box = page.Add(new UiSearchComboBoxNode
{
    Font = font,
    SearchPlaceholder = "搜索资源"
});
box.SetItems(["icon_gold", "icon_silver"]);
box.SelectionChanged += (_, index) => SelectAsset(index);
page.Add(new UiPopupLayerNode());`,
    },
    {
        id: 'lists', group: '布局与数据', title: '列表与滚动',
        description: '普通列表、两千条记录的虚拟列表和可拖动滚动条。',
        hint: '滚动中间列表，或拖动右侧滚动条查看后面的记录。',
        types: ['UiListNode', 'UiVirtualListNode', 'UiScrollViewNode', 'UiScrollbarNode'],
        code: `var list = page.Add(new UiVirtualListNode());
list.SetItems(2000, (row, index) =>
{
    row.Font = font;
    row.Text = $"资源 {index + 1:0000}";
});
var bar = page.Add(new UiScrollbarNode { BoundScrollView = list });`,
    },
    {
        id: 'data', group: '布局与数据', title: '树形与表格',
        description: '分层目录和带固定表头的虚拟数据表。',
        hint: '点击目录分支展开，或点击「大小 KB」表头切换排序。',
        types: ['UiTreeViewNode', 'UiDataGridNode'],
        code: `tree.SetItems([
    new UiTreeItem("root", "资源", [new("maps", "关卡")])
]);
grid.SetItems([
    new UiDataGridColumn("资源名称",
        i => names[i], (a, b) => string.CompareOrdinal(names[a], names[b]))
], names.Length);`,
    },
    {
        id: 'layout', group: '布局与数据', title: '分栏与布局',
        description: '拖动分隔条，让网格与流式容器重新排布。',
        hint: '拖动画布中的竖线调整两栏，再试试展开面板或读取安全区。',
        types: ['UiPanelNode', 'UiSplitViewNode', 'UiGridPanelNode', 'UiWrapPanelNode', 'UiStackPanelNode', 'UiExpanderNode', 'UiSafeAreaNode'],
        code: `var safe = page.Add(new UiSafeAreaNode());
var split = safe.Add(new UiSplitViewNode { Ratio = 0.52f });
split.FirstPane.Add(new UiGridPanelNode
{
    Columns = 0, MinimumColumnWidth = 86
});
split.SecondPane.Add(new UiExpanderNode { Title = "更多信息", Font = font });`,
    },
    {
        id: 'overlays', group: '显示与交互', title: '弹层与菜单',
        description: '锚点工具提示、上下文菜单和模态对话框。',
        hint: '悬停、右键或触摸长按试试。对话框标题栏可以拖动。',
        types: ['UiToolTipNode', 'UiContextMenu', 'UiPopupLayerNode', 'UiModalLayerNode', 'UiDialogNode'],
        code: `page.Add(new UiPopupLayerNode());
button.ToolTip = new UiToolTipNode { Text = "打开详情", Font = font };
var menu = new UiContextMenu { Font = font };
menu.AddItem("查看详情", _ => OpenDetails());
button.ContextMenu = menu;
modal.PushModal(router, dialog);`,
    },
    {
        id: 'tabs', group: '显示与交互', title: '标签页与焦点',
        description: '切换页面，体验焦点范围和页内状态保留。',
        hint: '修改「主显示器」，切换页签后再回来检查输入状态。',
        types: ['UiTabViewNode', 'UiFocusScopeNode'],
        code: `var tabs = page.Add(new UiTabViewNode { Font = font });
var settings = new UiFocusScopeNode { Layout = UiLayoutSpec.Fill() };
settings.DefaultFocus = settings.Add(new UiTextInputNode { Font = font });
tabs.AddTab("显示", settings);
tabs.AddTab("输入", inputPage);`,
    },
    {
        id: 'text', group: '显示与交互', title: '文本与 Markdown',
        description: '原生文本、可激活链接和可选取的 Markdown 内容。',
        hint: '点击链接，或选择 Markdown 文本后按 Ctrl+C。',
        types: ['UiLabelNode', 'UiTextNode', 'UiHyperlinkNode', 'UiMarkdownNode'],
        code: `var help = scroll.Add(new UiMarkdownNode
{
    Font = font,
    Markdown = "## 帮助\\n\\n查看[键位](settings:input)。",
    LinkActivated = target => OpenPage(target)
});`,
    },
    {
        id: 'media', group: '显示与交互', title: '图像与视频',
        description: '可点击纹理、九宫格边框和解码后绘入画布的视频。',
        hint: '点击纹理触发事件，或用下方按钮播放、暂停和重置视频。',
        types: ['UiImageNode', 'UiNineSlicePanelNode', 'UiVideoNode'],
        code: `var image = page.Add(new UiImageNode { Image = texture });
var panel = page.Add(new UiNineSlicePanelNode
{
    Image = frameTexture,
    ImageSlice = new UiThickness(5)
});
page.Add(new UiVideoNode { Player = Videos.Open(clip) });`,
    },
    {
        id: 'drag', group: '显示与交互', title: '物品拖放',
        description: '同一 UI 根内的拾取、放下和目标高亮。',
        hint: '把治疗药剂拖到另一个槽位。键盘和手柄也可用确认键拾取与放下。',
        types: ['UiDragDropBehavior', 'UiButtonNode'],
        code: `source.DragDrop = new UiDragDropBehavior
{
    CreatePayload = () => item
};
target.DragDrop = new UiDragDropBehavior
{
    CanDrop = drop => CanEquip(drop.Payload),
    Dropped = drop => Equip(drop.Payload)
};`,
    },
];
