using WindEngine.Video;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Text;
using WindEngine.Text.Vertical;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;
using WindEngine.UI.Scrolling;
using WindEngine.UI.Styling;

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
            var tabs = area.Add(new UiTabViewNode { Layout = UiLayoutSpec.Stretch(16, 12, 16, 10), Font = smallFont });
            string[] topics = ["编辑字素", "字形与方向", "换行与回退", "竖排列序"];
            foreach (string topic in topics)
            {
                var tab = tabs.AddTab(topic, new UiPanelNode());
                tab.NormalColor = edgeColor;
                tab.FocusColor = accent;
            }
            tabs.SelectionChanged += (_, index) => Show(index);
            Show(0);

            void Show(int index)
            {
                if (tabs.SelectedPage.Children.Count != 0) return;
                var scroll = tabs.SelectedPage.Add(new UiScrollViewNode { Layout = UiLayoutSpec.Fill(), BounceEnabled = false });
                var content = scroll.Add(new UiStackPanelNode
                {
                    Layout = new UiLayoutSpec { AnchorMax = new(1, 0) },
                    Orientation = UiOrientation.Vertical,
                    HorizontalContentAlignment = UiHorizontalAlignment.Stretch,
                    Padding = new UiThickness(18, 12),
                    Spacing = 10
                });

                switch (index)
                {
                    case 0:
                        AddCaption("编辑样例 · 可试方向键、退格、双击选词和复制");
                        var editor = content.Add(new UiTextInputNode
                        {
                            Layout = new UiLayoutSpec { Height = 114 },
                            AccessibleName = "编辑 Unicode 样例",
                            Font = bodyFont, Multiline = true,
                            Text = "A👩‍💻B  e\u0301  🇨🇳\nעברית (42) ABC\nภาษาไทยเป็นภาษาไทย"
                        });
                        editor.TextChanged += (_, text) => Report("TextInput", $"UTF-16 长度 {text.Length}");
                        content.Add(new UiHyperlinkNode
                        {
                            Layout = new UiLayoutSpec { Height = 34 },
                            Font = bodyFont,
                            Text = "打开 Markdown 阅读器",
                            Activated = _ => app.SelectDemo("markdown")
                        });
                        break;
                    case 1:
                        AddCaption("Emoji · ZWJ、肤色、旗帜、键帽");
                        content.Add(new UiTextNode
                        {
                            Layout = new UiLayoutSpec { Height = 42 },
                            Font = titleFont,
                            Text = "👩‍💻   👨‍👩‍👧‍👦   👍🏽   🇨🇳   1️⃣"
                        });
                        AddSample("组合字素 · 预组 é 与 e + U+0301",
                            "Café  /  Cafe\u0301    A\u030A\u0301    n\u0303    \U00020000\u0301");
                        AddSample("双向混排 · 英文、希伯来文、阿拉伯文和数字",
                            "Quest 42 | \u2067עברית (123)\u2069 | \u2067العَرَبِيَّة (٧)\u2069 | 中文");
                        AddSample("变体选择符 · VS15 文本外观，VS16 Emoji 外观",
                            "🌡\uFE0E  /  🌡\uFE0F     ❤\uFE0E  /  ❤\uFE0F");
                        AddSample("补充平面 · CJK 扩展 B、女真文、哥特文",
                            "\U00020000   \U00018E00   \U00010348");
                        break;
                    case 2:
                        AddSample("混合文字与字体回退",
                            "中文 · 日本語 · 한글 · Tiếng Việt · Ελληνικά · हिन्दी · বাংলা · བོད་ཡིག");
                        AddSample("数学字母、乐符、棋子和盲文", "𝔘𝕟𝕚𝕔𝕠𝕕𝕖   ∑ ∫ √   𝄞   ♞   ⠿");
                        AddSample("连续书写时的词典断行 · 泰文、缅文",
                            "ภาษาไทยเป็นภาษาที่เขียนต่อเนื่องกันโดยไม่เว้นวรรคทุกคำภาษาไทย\n" +
                            "မြန်မာနိုင်ငံဘာသာစကားမြန်မာနိုင်ငံဘာသာစကားမြန်မာနိုင်ငံဘာသာစကား");
                        AddSample("零宽空格、不换行空格和软连字符",
                            "可断行：零宽\u200B空格    粘在一起：10\u00A0km    可断词：co\u00ADoperate");
                        break;
                    case 3:
                        AddCaption("竖排列序（左图从右到左，右图从左到右）");
                        var vertical = content.Add(new UiPanelNode
                        {
                            Layout = new UiLayoutSpec { Height = 160 },
                            FillColor = new Color(22, 30, 40)
                        });
                        const string verticalText = "天地玄黃、\n宇宙洪荒。";
                        vertical.Add(new UiLabelNode
                        {
                            Layout = new UiLayoutSpec { AnchorMax = new(.5f, 1) },
                            Font = titleFont, Text = verticalText,
                            HorizontalAlignment = UiHorizontalAlignment.Center,
                            VerticalColumns = VerticalColumnOrder.RightToLeft
                        });
                        vertical.Add(new UiLabelNode
                        {
                            Layout = new UiLayoutSpec { AnchorMin = new(.5f, 0), AnchorMax = new(1, 1) },
                            Font = titleFont, Text = verticalText,
                            HorizontalAlignment = UiHorizontalAlignment.Center,
                            VerticalColumns = VerticalColumnOrder.LeftToRight
                        });
                        break;
                }

                void AddCaption(string text) => content.Add(new UiLabelNode
                {
                    Layout = new UiLayoutSpec { HorizontalAlignment = UiHorizontalAlignment.Stretch },
                    Font = smallFont, Text = text, TextColor = muted, Wrapping = UiTextWrapping.Wrap
                });

                void AddSample(string caption, string sample)
                {
                    AddCaption(caption);
                    content.Add(new UiLabelNode
                    {
                        Layout = new UiLayoutSpec { HorizontalAlignment = UiHorizontalAlignment.Stretch },
                        Font = titleFont, Text = sample, Wrapping = UiTextWrapping.Wrap,
                        Padding = new UiThickness(0, 0, 0, 9)
                    });
                }
            }
        }

        private void Markdown(UiPanelNode area)
        {
            EnsureImages();
            var notes = ReadingPane(area).Add(new UiMarkdownNode
            {
                Layout = new UiLayoutSpec { AnchorMax = new(1, 0), Margin = new UiThickness(18, 12) },
                Style = new UiMarkdownStyle { Font = bodyFont, HeadingFont = titleFont, CodeFont = smallFont },
                ResolveImage = source => source == "map-icon" ? sampleImage : null,
                Markdown = """
                    # 遗迹调查记录

                    ![关卡图标](map-icon) **A-17 区域** · 第三次勘察 · 调查状态 *进行中*

                    [行动路线](#行动路线) · [补给清单](#补给清单) · [脚本片段](#脚本片段)

                    > **值班记录**：北门可以通行。保持与第二小队的联络。
                    >
                    > > 电台收到混合文本：中文 ABC · עברית (42) · العربية · 👩‍💻

                    ---

                    ## 行动路线

                    1. 从北门进入，查看 `gate_north` 的状态。
                       - 检查照明是否开启。
                       - 标记两条撤离路线。
                         - 主路线：北门。
                         - 备用路线：旧站台。
                    2. 复核地图，清点并登记补给。

                    ## 补给清单

                    | 物资 | 槽位 | 数量 |
                    | :--- | :---: | ---: |
                    | 治疗药剂 | A1 | 2 |
                    | 能量晶体 | A2 | 12 |
                    | 侦察标记 📍 | B1 | 1 |

                    ## 脚本片段

                    ```csharp
                    var supply = new[] { "药剂", "晶体", "标记" };
                    foreach (string item in supply)
                    {
                        Console.WriteLine($"已登记：{item}");
                    }
                    ```

                    ### 跨样式选区

                    试着从 **Café** 选到 *עברית (42)*，再跨过 `ID-A17` 和 👩‍💻。

                    [回到顶部](#遗迹调查记录) · [查看 Unicode 排版][unicode]

                    [unicode]: text
                    """,
            });
            notes.LinkActivated = target =>
            {
                if (notes.ScrollToHeading(target))
                    Report("Markdown", $"跳到 {target}");
                else if (target == "text")
                    app.SelectDemo(target);
            };
        }

        private UiScrollViewNode ReadingPane(UiPanelNode area)
        {
            var panel = Card(area, 24, 24, 720, 392);
            var scroll = panel.Add(new UiScrollViewNode
            {
                Layout = UiLayoutSpec.Stretch(1, 1, 15, 1), BounceEnabled = false
            });
            panel.Add(new UiScrollbarNode
            {
                Layout = UiLayoutSpec.TopRight(1, 1, 12, 390),
                BoundScrollView = scroll, TrackColor = panelColor, ThumbColor = edgeColor
            });
            return scroll;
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
            var node = video.Add(new UiVideoNode { Layout = Place(18, 61, 312, 213) });
            var loading = Label(video, "按需加载无声 MP4", Place(18, 138, 312, 42), bodyFont, muted);
            loading.HorizontalAlignment = UiHorizontalAlignment.Center;
            var open = Button(video, "加载并播放", 18, 311, 312, () => { });
            open.Activated = _ =>
            {
                open.Visible = false;
                loading.Text = "正在加载视频…";
                StartPreviewVideo(node, loading, ShowControls);
            };

            void ShowControls(VideoPlayer player)
            {
                Button(video, "播放 / 暂停", 18, 311, 170, () =>
                {
                    if (player.State == VideoPlaybackState.Playing)
                        player.Pause();
                    else
                        player.Play();
                    Report("Video", player.State == VideoPlaybackState.Playing ? "正在播放" : "已暂停");
                });
                Button(video, "回到开头", 198, 311, 132, () =>
                {
                    player.Seek(TimeSpan.Zero);
                    Report("Video", "回到开头");
                });
            }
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
            var buffer = new PixelBuffer(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    buffer.Pixels[y * size + x] = unchecked((int)getColor(x, y).ToInt());
                }
            }

            buffer.Upload(driver, image);
            return image;
        }
    }
}
