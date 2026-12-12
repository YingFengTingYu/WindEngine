using WindEngine.Graphics.Drawing;
using WindEngine.UI.Collections;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;
using WindEngine.UI.Scrolling;

namespace WindEngine.Samples.UiGallery
{
    internal sealed partial class GalleryDemos
    {
        private void Lists(UiPanelNode area)
        {
            var ordinary = Card(area, 24, 24, 224, 392);
            Heading(ordinary, "普通列表", 14, 10, 198);
            var list = ordinary.Add(new UiListNode { Layout = Place(14, 55, 196, 317), BounceEnabled = false });
            string[] rooms = ["入口大厅", "训练场", "装备室", "图书馆", "观察台", "机房", "部署区", "试验室", "展览厅", "出口"];
            foreach (string room in rooms)
            {
                list.AddTextItem(room, bodyFont, null);
            }

            list.SelectionChanged += (_, index) => Report("List", index < 0 ? "取消选择" : rooms[index]);
            var virtualCard = Card(area, 272, 24, 224, 392);
            Heading(virtualCard, "虚拟列表", 14, 10, 198);
            var virtualList = virtualCard.Add(new UiVirtualListNode { ItemHeight = 36, Layout = Place(14, 55, 196, 317) });
            virtualList.SetItems(2_000, (row, index) => { row.Text = $"资源 {index + 1:0000}"; row.Font = bodyFont; });
            virtualList.SelectionChanged += (_, index) => Report("VirtualList", $"第 {index + 1} 项，共 2,000 项");
            var scrollCard = Card(area, 520, 24, 224, 392);
            Heading(scrollCard, "滚动容器", 14, 10, 198);
            var scroll = scrollCard.Add(new UiScrollViewNode { Layout = Place(14, 55, 171, 317), FillColor = new Color(22, 30, 40) });
            var content = scroll.Add(new UiStackPanelNode
            {
                Layout = new UiLayoutSpec { HorizontalAlignment = UiHorizontalAlignment.Stretch },
                Orientation = UiOrientation.Vertical,
                HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
                Padding = new UiThickness(8, 4)
            });
            for (int i = 1; i <= 24; i++)
            {
                Label(content, $"记录 {i:00}", new UiLayoutSpec { Height = 32 }, bodyFont, Color.White);
            }

            scrollCard.Add(new UiScrollbarNode { Layout = Place(188, 55, 20, 317), BoundScrollView = scroll });
        }

        private void Data(UiPanelNode area)
        {
            var left = Card(area, 24, 24, 254, 392);
            Heading(left, "资源目录", 14, 10, 226);
            var tree = left.Add(new UiTreeViewNode { Font = bodyFont, Layout = Place(14, 55, 226, 317), ItemHeight = 36 });
            tree.SetItems([
                new UiTreeItem("game", "游戏资源", [
                    new UiTreeItem("art", "美术", [new UiTreeItem("forest", "森林背景"), new UiTreeItem("ui", "界面图集")]),
                    new UiTreeItem("audio", "音频", [new UiTreeItem("click", "按钮音效"), new UiTreeItem("theme", "主题音乐")]),
                    new UiTreeItem("maps", "关卡", [new UiTreeItem("map-1", "训练场"), new UiTreeItem("map-2", "观察台")])
                ]),
                new UiTreeItem("modules", "Mod", [new UiTreeItem("achievements", "成就模组")])
            ]);
            tree.SetExpanded("game", true);
            tree.SelectItem("art");
            tree.SelectionChanged += (_, item) => Report("TreeView", item?.Text ?? "取消选择");

            var right = Card(area, 302, 24, 442, 392);
            Heading(right, "资源明细", 14, 10, 412);
            var grid = right.Add(new UiDataGridNode { Font = smallFont, RowHeight = 34, Layout = Place(14, 55, 414, 317) });
            int Size(int row) => (row * 131 + 48) % 950 + 14;
            grid.SetItems([
                new UiDataGridColumn("资源名称", i => $"asset_{i + 1:0000}", (a, b) => a.CompareTo(b), 2.2f),
                new UiDataGridColumn("大小 KB", i => Size(i).ToString(), (a, b) => Size(a).CompareTo(Size(b)), 1.2f),
                new UiDataGridColumn("类别", i => i % 3 == 0 ? "音频" : "图像", Weight: 1)
            ], 1_000);
            grid.SelectionChanged += (_, index) => Report("DataGrid", index < 0 ? "取消选择" : $"源数据 asset_{index + 1:0000}");
        }

        private void Layouts(UiPanelNode area)
        {
            var split = area.Add(new UiSplitViewNode { Layout = Place(24, 24, 720, 392), FirstMinimumSize = 228, SecondMinimumSize = 258, Ratio = 0.52f });
            split.RatioChanged += (_, ratio) => Report("SplitView", $"左栏 {ratio:P0}");
            split.FirstPane.FillColor = split.SecondPane.FillColor = panelColor;
            Heading(split.FirstPane, "等宽网格", 16, 10, 200);
            var grid = split.FirstPane.Add(new UiGridPanelNode
            {
                Layout = UiLayoutSpec.Top(16, 55, 16, 126), Columns = 0, MinimumColumnWidth = 86, ColumnSpacing = 8, RowSpacing = 8
            });
            foreach (string name in new[] { "图像", "音频", "字体", "脚本", "关卡", "材质" })
            {
                grid.Add(new UiButtonNode { Font = smallFont, Text = name, Layout = new UiLayoutSpec { Height = 37 }, Activated = _ => Report("GridPanel", name) });
            }

            Heading(split.FirstPane, "流式换行", 16, 200, 200);
            var wrap = split.FirstPane.Add(new UiWrapPanelNode { Layout = UiLayoutSpec.Top(16, 248, 16, 118), ColumnSpacing = 8, RowSpacing = 8 });
            foreach ((string name, int width) in new[] { ("键盘", 79), ("手柄", 85), ("触摸屏", 103), ("鼠标", 79), ("窗口", 80) })
            {
                wrap.Add(new UiButtonNode { Font = smallFont, Text = name, Layout = UiLayoutSpec.Size(width, 38), Activated = _ => Report("WrapPanel", name) });
            }

            Heading(split.SecondPane, "垂直堆叠", 16, 10, 210);
            var stack = split.SecondPane.Add(new UiStackPanelNode
            {
                Layout = UiLayoutSpec.Top(16, 55, 16, 310), Orientation = UiOrientation.Vertical,
                HorizontalContentAlignment = UiHorizontalAlignment.Stretch, Spacing = 9
            });
            var expander = stack.Add(new UiExpanderNode { Title = "更多布局信息", Font = bodyFont });
            expander.ExpandedChanged = (_, open) => Report("Expander", open ? "已展开" : "已收起");
            Label(expander.Content, "拖动分隔条改变两栏宽度。", new UiLayoutSpec { Height = 35 }, smallFont, muted);
            Label(expander.Content, "左侧的流式元素会随宽度换行。", new UiLayoutSpec { Height = 35 }, smallFont, muted);
            var safeButton = stack.Add(new UiButtonNode { Text = "读取窗口安全区", Font = smallFont, Layout = new UiLayoutSpec { Height = 38 } });
            safeButton.Activated = _ =>
            {
                UiRect box = app.SafeAreaBounds;
                Report("SafeArea", $"{box.Width:0} × {box.Height:0} 逻辑单位");
            };
        }

        private void Drag(UiPanelNode area)
        {
            var board = Card(area, 24, 24, 720, 392);
            Heading(board, "物品栏", 18, 16, 400);
            Caption(board, "拖动物品到另一个槽位。手柄可用确认键拾取和放下。", 18, 67, 684);
            string[] items = ["治疗药剂", "能量晶体", ""];
            var slots = new UiButtonNode[items.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                int index = i;
                var slot = board.Add(new UiButtonNode { Font = titleFont, Layout = Place(18 + i * 232, 132, 216, 146) });
                slot.DragDrop = new UiDragDropBehavior
                {
                    CreatePayload = () => items[index].Length == 0 ? null : index,
                    CanDrop = drop => drop.Payload is int source && source != index && items[source].Length > 0,
                    Dropped = drop =>
                    {
                        int source = (int)drop.Payload;
                        string moved = items[source];
                        (items[source], items[index]) = (items[index], items[source]);
                        RefreshSlot(source);
                        RefreshSlot(index);
                        Report("DragDrop", $"{moved} → 槽位 {index + 1}");
                    }
                };
                slots[i] = slot;
                RefreshSlot(i);
                Caption(board, $"槽位 {i + 1}", 18 + i * 232, 294, 216);
            }

            void RefreshSlot(int i)
            {
                slots[i].Text = items[i].Length == 0 ? "空槽位" : items[i];
                slots[i].NormalColor = items[i].Length == 0 ? new Color(42, 54, 70) : new Color(66, 92, 122);
                slots[i].TextColor = items[i].Length == 0 ? muted : Color.White;
                slots[i].NotifyAccessibilityChanged();
            }
        }
    }
}
