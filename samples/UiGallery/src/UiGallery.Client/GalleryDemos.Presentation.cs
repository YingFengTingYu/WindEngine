using WindEngine.UI;

namespace WindEngine.Samples.UiGallery
{
    internal sealed partial class GalleryDemos
    {
        private void Overlays(UiPanelNode area)
        {
            var panel = Card(area, 24, 24, 720, 392);
            Heading(panel, "弹出层", 18, 12, 684);
            Caption(panel, "悬停查看提示，右键或长按打开菜单。", 18, 56, 684);
            var help = Button(panel, "悬停提示", 18, 103, 206, () => Report("Tooltip", "可用悬停或手柄焦点查看"));
            help.ToolTip = new UiToolTipNode { Text = "Tooltip 会跟随锚点，并在画布边缘自动调整位置。", Font = smallFont };
            var menu = new UiContextMenu { Font = bodyFont };
            menu.AddItem("查看详情", _ => Report("ContextMenu", "查看详情"));
            menu.AddItem("复制资源名", _ => Report("ContextMenu", "资源名 asset_001"));
            menu.AddItem("未启用的命令", _ => { }, () => false);
            var menuButton = Button(panel, "打开菜单", 247, 103, 206, () => { });
            menuButton.ContextMenu = menu;
            menuButton.Activated = context => menu.Open(context.InputRouter, menuButton);
            var modal = area.Add(new UiModalLayerNode { ZIndex = 1 });
            var showDialog = Button(panel, "打开对话框", 476, 103, 226, () => { });
            showDialog.Activated = context =>
            {
                var dialog = new UiDialogNode
                {
                    Layout = UiLayoutSpec.Center(526, 228), Title = "应用显示设置？", DragRegionHeight = 57,
                    FillColor = panelColor, DrawBorder = true, BorderColor = accent
                };
                Heading(dialog, dialog.Title, 20, 10, 480);
                Caption(dialog, "拖动标题栏可移动对话框。按 Esc 或取消可关闭。", 20, 75, 482);
                void Close(string result)
                {
                    modal.PopTopModal(context.InputRouter);
                    Report("Dialog", result);
                }

                dialog.DefaultFocus = Button(dialog, "应用", 20, 157, 143, () => Close("已应用"));
                Button(dialog, "取消", 176, 157, 143, () => Close("已取消"));
                dialog.CancelRequested = _ => Close("已取消");
                modal.PushModal(context.InputRouter, dialog);
                Report("ModalLayer", "对话框打开");
            };
            area.Add(new UiPopupLayerNode());
        }

        private void Tabs(UiPanelNode area)
        {
            var frame = Card(area, 24, 24, 720, 392);
            var tabs = frame.Add(new UiTabViewNode { Font = bodyFont, Layout = Place(14, 14, 692, 364) });
            var settings = new UiFocusScopeNode { Layout = UiLayoutSpec.Fill() };
            Heading(settings, "显示设置", 12, 16, 500);
            Caption(settings, "编辑设置后切换标签页，再回来查看保留状态。", 12, 59, 600);
            var name = settings.Add(new UiTextInputNode { Font = bodyFont, Text = "主显示器", Layout = Place(12, 104, 410, 44) });
            name.Submitted += (_, value) => Report("FocusScope", value);
            settings.DefaultFocus = name;
            var input = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
            Heading(input, "输入设置", 12, 16, 500);
            var toggle = input.Add(new UiToggleNode { Text = "反转镜头", Font = bodyFont, Layout = Place(12, 69, 322, 46) });
            toggle.CheckedChanged = (_, value) => Report("Toggle", value ? "反转已启用" : "反转已禁用");
            var about = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
            Heading(about, "关于此示例", 12, 16, 500);
            Caption(about, "可点击页签，也可用手柄肩键切换。", 12, 61, 600);
            tabs.AddTab("显示", settings);
            tabs.AddTab("输入", input);
            tabs.AddTab("关于", about);
            tabs.SelectionChanged += (_, index) => Report("TabView", new[] { "显示", "输入", "关于" }[index]);
        }

        private void Text(UiPanelNode area)
        {
            var panel = Card(area, 24, 24, 720, 392);
            Heading(panel, "原生文本与链接", 18, 10, 680);
            panel.Add(new UiTextNode { Text = "UiTextNode 直接绘制单行文本", Font = bodyFont, TextColor = muted, Layout = Place(18, 49, 670, 30) });
            var link = panel.Add(new UiHyperlinkNode { Text = "点击此链接记录一次操作", Font = bodyFont, Layout = Place(18, 84, 403, 32) });
            link.Activated = _ => Report("Hyperlink", "链接已激活");
            var scroll = panel.Add(new UiScrollViewNode { Layout = Place(18, 128, 684, 246), FillColor = new Color(22, 30, 40), BounceEnabled = false });
            scroll.Add(new UiMarkdownNode
            {
                Font = bodyFont,
                Layout = new UiLayoutSpec { HorizontalAlignment = UiHorizontalAlignment.Stretch, Margin = new UiThickness(14, 8) },
                Markdown = """
                    ## Markdown 阅读区

                    支持 **加粗**、*强调*、选区复制和 [页内操作](demo:open)。

                    | 操作 | 输入方式 |
                    | --- | --- |
                    | 滚动内容 | 滚轮或触控 |
                    | 复制文本 | 选中文字后按 Ctrl+C |
                    | 打开链接 | 点击或按确认键 |
                    """,
                LinkActivated = _ => Report("Markdown", "页内操作已激活")
            });
        }

        private void Media(UiPanelNode area)
        {
            EnsureImages();
            var images = Card(area, 24, 24, 348, 392);
            Heading(images, "图片与九宫格", 18, 12, 310);
            var image = images.Add(new UiImageNode { Image = sampleImage, Clickable = true, Layout = Place(18, 61, 135, 135) });
            image.AccessibleName = "示例纹理";
            image.Activated = _ => Report("Image", "图片已激活");
            Caption(images, "可以点击图像。", 168, 108, 174);
            var nineSlice = images.Add(new UiNineSlicePanelNode
            {
                Image = panelImage, ImageSlice = new UiThickness(5), ContentPadding = new UiThickness(12), Layout = Place(18, 236, 312, 113)
            });
            Label(nineSlice, "固定边框，拉伸填充中心", UiLayoutSpec.Fill(), bodyFont, Color.White);

            var video = Card(area, 396, 24, 348, 392);
            Heading(video, "视频控件", 18, 12, 312);
            var node = video.Add(new UiVideoNode { AutoPlay = false, Layout = Place(18, 61, 312, 213) });
            var player = app.Videos.Open(new GalleryResources(app.Resources).PreviewClip);
            player.IsLooping = true;
            node.Player = player;
            Button(video, "播放 / 暂停", 18, 311, 170, () =>
            {
                if (player.State == VideoPlaybackState.Playing)
                {
                    player.Pause();
                }
                else
                {
                    player.Play();
                }

                Report("Video", player.State == VideoPlaybackState.Playing ? "正在播放" : "已暂停");
            });
            Button(video, "回到开头", 198, 311, 132, () =>
            {
                player.Seek(TimeSpan.Zero);
                Report("Video", "回到开头");
            });
        }

        private void EnsureImages()
        {
            if (sampleImage != null)
            {
                return;
            }

            sampleImage = MakeImage(72, (x, y) =>
            {
                int distance = Math.Abs(36 - x) + Math.Abs(36 - y);
                if (distance < 22 && Math.Abs(x - y) < 8)
                {
                    return accent;
                }

                if (distance < 28)
                {
                    return new Color(87, 158, 208);
                }

                return (x / 9 + y / 9) % 2 == 0 ? new Color(42, 61, 82) : new Color(24, 37, 52);
            });
            panelImage = MakeImage(16, (x, y) =>
            {
                int left = Math.Min(x, 15 - x);
                int top = Math.Min(y, 15 - y);
                return left + top < 3 ? Color.Transparent : Math.Min(left, top) < 2 ? new Color(87, 158, 208) : new Color(35, 49, 66);
            });
        }

        private DeviceImage MakeImage(int size, Func<int, int, Color> getColor)
        {
            var driver = app.Render.GraphicsDriver;
            DeviceImage image = driver.CreateImage(size, size);
            int[] pixels = new int[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    pixels[y * size + x] = unchecked((int)getColor(x, y).ToInt());
                }
            }

            driver.SetImageData(image, pixels);
            return image;
        }
    }
}
