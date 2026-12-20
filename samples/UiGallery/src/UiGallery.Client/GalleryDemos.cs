using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;
using WindEngine.UI.Overlays;

namespace WindEngine.Samples.UiGallery
{
    internal sealed partial class GalleryDemos : IDisposable
    {
        private static readonly Color panelColor = GalleryStyle.Surface;
        private static readonly Color edgeColor = GalleryStyle.Border;
        private static readonly Color muted = GalleryStyle.Muted;
        private static readonly Color accent = GalleryStyle.Accent;
        private readonly GalleryApp app;
        private readonly Font titleFont;
        private readonly Font bodyFont;
        private readonly Font smallFont;
        private DeviceImage sampleImage;
        private DeviceImage panelImage;
        private UiProgressBarNode runningProgress;
        private UiInfoBarNode progressNotice;

        internal GalleryDemos(GalleryApp app)
        {
            this.app = app;
            titleFont = app.Fonts.Create(24);
            bodyFont = app.Fonts.Create(19);
            smallFont = app.Fonts.Create(16);
        }

        internal void Reset()
        {
            ResetLesson();
            runningProgress = null;
            progressNotice = null;
        }

        internal void Build(UiPanelNode area, string id)
        {
            switch (id)
            {
                case "buttons": Buttons(area); break;
                case "editing": Editing(area); break;
                case "choices": Choices(area); break;
                case "lists": Lists(area); break;
                case "data": Data(area); break;
                case "layout": Layouts(area); break;
                case "overlays": Overlays(area); break;
                case "tabs": Tabs(area); break;
                case "text": Text(area); break;
                case "markdown": Markdown(area); break;
                case "media": Media(area); break;
                case "drag": Drag(area); break;
                case "feedback": Feedback(area); break;
                default: BuildLesson(area, id); break;
            }

            foreach (var node in area.EnumerateDepthFirst())
            {
                if (node is UiSliderNode slider)
                    GalleryStyle.StyleSlider(slider);
                else if (node is UiButtonNode button && button.GetType() == typeof(UiButtonNode))
                {
                    button.NormalColor = GalleryStyle.Border;
                    button.HoverColor = new Color(0x385166);
                    button.PressedColor = GalleryStyle.Selection;
                    button.FocusColor = accent;
                }
            }
        }

        internal void Update(double seconds)
        {
            updateLesson?.Invoke(seconds);
            if (runningProgress == null)
            {
                return;
            }

            runningProgress.Value = Math.Min(1f, runningProgress.Value + (float)seconds / 3f);
            if (runningProgress.Value == 1f)
            {
                runningProgress = null;
                progressNotice.Text = "资源准备完成";
                progressNotice.Kind = UiNoticeKind.Success;
                progressNotice.Visible = true;
                Report("ProgressBar", "加载完成 · 100%");
            }
        }

        private void Feedback(UiPanelNode area)
        {
            var loading = Card(area, 24, 24, 720, 181);
            Heading(loading, "加载状态", 18, 12, 350);
            Caption(loading, "确定进度", 18, 56, 210);
            var progress = loading.Add(new UiProgressBarNode
            {
                Layout = Place(18, 91, 364, 10), AccessibleName = "资源加载进度", Value = 0.35f
            });
            Caption(loading, "等待响应", 18, 111, 210);
            loading.Add(new UiProgressBarNode
            {
                Layout = Place(18, 146, 364, 10), IsIndeterminate = true, AccessibleName = "等待服务器响应"
            });
            loading.Add(new UiSeparatorNode { Layout = Place(405, 52, 1, 105), Orientation = UiOrientation.Vertical, LineColor = edgeColor });
            loading.Add(new UiProgressRingNode { Layout = Place(439, 70, 47, 47), AccessibleName = "连接中" });
            Caption(loading, "连接中…", 501, 80, 180);
            Button(loading, "开始加载", 500, 121, 182, () =>
            {
                progress.Value = 0f;
                runningProgress = progress;
                progressNotice.Kind = UiNoticeKind.Information;
                progressNotice.Text = "正在准备资源…";
                progressNotice.Visible = true;
                Report("ProgressBar", "开始加载");
            });

            var messages = Card(area, 24, 222, 720, 194);
            Heading(messages, "提示消息", 18, 10, 320);
            progressNotice = messages.Add(new UiInfoBarNode
            {
                Layout = UiLayoutSpec.Top(18, 53, 18, 74),
                Text = "设置已保存，可以继续操作当前界面。",
                Kind = UiNoticeKind.Success,
                Font = bodyFont
            });
            progressNotice.DismissButton.Visible = true;
            progressNotice.DismissButton.AccessibleName = "关闭状态提示";
            progressNotice.Dismissed += _ => Report("InfoBar", "提示已关闭");
            var toast = area.Add(new UiToastLayerNode { Font = bodyFont });
            Button(messages, "显示 Toast", 18, 141, 172, () =>
            {
                toast.Show("设置已保存", UiNoticeKind.Success);
                Report("Toast", "设置已保存 · 3 秒");
            });
            Button(messages, "显示警告", 202, 141, 172, () =>
            {
                progressNotice.Kind = UiNoticeKind.Warning;
                progressNotice.Text = "连接不稳定，请检查网络后重试。";
                progressNotice.Visible = true;
                Report("InfoBar", "警告已显示");
            });
        }

        private void Buttons(UiPanelNode area)
        {
            var basic = Card(area, 24, 24, 348, 392);
            Heading(basic, "按钮与开关", 18, 12, 305);
            Button(basic, "普通按钮", 18, 67, 310, () => Report("Button", "已激活"));
            var toggle = basic.Add(new UiToggleNode { Font = bodyFont, Layout = Place(18, 127, 310, 46), Text = "切换背景音乐" });
            toggle.CheckedChanged = (_, value) => Report("Toggle", value ? "已开启" : "已关闭");
            var check = basic.Add(new UiCheckboxNode { Font = bodyFont, Layout = Place(18, 187, 310, 46), Text = "显示帧率" });
            check.SetChecked(true);
            check.CheckedChanged = (_, value) => Report("CheckBox", value ? "已勾选" : "已取消");

            var options = Card(area, 396, 24, 348, 392);
            Heading(options, "单选组", 18, 12, 305);
            Caption(options, "画面质量", 18, 56, 305);
            var radios = options.Add(new UiRadioGroupNode
            {
                Layout = Place(18, 92, 312, 176), Orientation = UiOrientation.Vertical, Font = bodyFont,
                Spacing = 8, HorizontalContentAlignment = UiHorizontalAlignment.Stretch
            });
            string[] choices = ["性能优先", "均衡", "画质优先"];
            foreach (string choice in choices)
            {
                radios.AddOption(choice).Layout = new UiLayoutSpec { Height = 45 };
            }

            radios.SelectedIndex = 1;
            radios.SelectionChanged += (_, index) => Report("RadioGroup", choices[index]);
        }

        private void Editing(UiPanelNode area)
        {
            var panel = Card(area, 24, 24, 720, 392);
            Heading(panel, "文本输入", 18, 10, 390);
            var player = panel.Add(new UiTextInputNode
            {
                Font = bodyFont, Placeholder = "输入玩家名称并按 Enter（最多 16 个字）", AccessibleName = "玩家名称",
                MaxGraphemes = 16, ClearButtonEnabled = true, SelectAllOnFocus = true,
                CaretBlinkInterval = TimeSpan.FromMilliseconds(500), Layout = Place(18, 55, 684, 46)
            });
            player.Submitted += (_, value) => Report("TextInput", value);
            player.TextRejected += (_, reason) => Report("TextInput", reason == TextRejection.GraphemeLimit
                ? "玩家名称最多 16 个字" : "玩家名称只接受一行");
            var notes = panel.Add(new UiTextInputNode
            {
                Font = bodyFont, Multiline = true, DragSelectionEnabled = true, Placeholder = "在这里输入多行备注",
                Text = "这里可以输入中文、选择文字和换行。\n试试鼠标拖选或 Ctrl+Z。", Layout = Place(18, 116, 684, 94)
            });
            notes.TextChanged += (_, value) => Report("TextInput.Multiline", $"UTF-16 长度 {value.Length}");
            Heading(panel, "数值输入", 18, 233, 390);
            var number = panel.Add(new UiNumericInputNode { Font = bodyFont, Layout = Place(18, 284, 274, 48), AccessibleName = "音量数值" });
            number.SetRange(0, 100);
            number.Step = 5;
            number.Value = 60;
            var slider = panel.Add(new UiSliderNode
            {
                Layout = Place(326, 285, 376, 44), Maximum = 100, Step = 5, Value = 60, AccessibleName = "音量滑块"
            });
            number.ValueChanged += (_, value) => { slider.SetValue((double)value, false); Report("NumericInput", $"{value:0}%"); };
            slider.ValueChanged = (_, value) => { number.Value = (decimal)value; Report("Slider", $"{value:0}%"); };
        }

        private void Choices(UiPanelNode area)
        {
            var panel = Card(area, 24, 24, 720, 392);
            Heading(panel, "下拉选择", 18, 10, 600);
            Caption(panel, "显示模式", 18, 57, 310);
            var combo = panel.Add(new UiComboBoxNode { Font = bodyFont, Layout = Place(18, 88, 325, 47) });
            string[] modes = ["窗口", "无边框窗口", "全屏"];
            combo.SetItems(modes, 0);
            combo.SelectionChanged += (_, index) => Report("ComboBox", modes[index]);
            Caption(panel, "搜索资源名称", 370, 57, 331);
            var searchable = panel.Add(new UiSearchComboBoxNode
            {
                Font = bodyFont, SearchPlaceholder = "试着输入 gold 或 图标", NoResultsText = "没有匹配资源",
                Placeholder = "选择资源…", Layout = Place(370, 88, 332, 47)
            });
            string[] assets = ["icon_silver 图标", "icon_gold 图标", "panel_dark 面板", "forest_bg 森林", "click 上屏音效"];
            searchable.SetItems(assets);
            searchable.SelectionChanged += (_, index) => Report("SearchComboBox", assets[index]);
            area.Add(new UiPopupLayerNode());
        }

        private UiPanelNode Card(UiNode parent, float x, float y, float width, float height) => parent.Add(new UiPanelNode
        {
            Layout = Place(x, y, width, height), FillColor = panelColor, DrawBorder = true, BorderColor = edgeColor
        });

        private UiLabelNode Heading(UiNode parent, string text, float x, float y, float width) =>
            Label(parent, text, Place(x, y, width, 36), titleFont, Color.White);

        private UiLabelNode Caption(UiNode parent, string text, float x, float y, float width) =>
            Label(parent, text, Place(x, y, width, 30), smallFont, muted);

        private UiLabelNode Label(UiNode parent, string text, UiLayoutSpec layout, Font font, Color color) =>
            parent.Add(new UiLabelNode { Text = text, Font = font, TextColor = color, Layout = layout });

        private UiButtonNode Button(UiNode parent, string text, float x, float y, float width, Action action)
        {
            var button = parent.Add(new UiButtonNode { Text = text, Font = bodyFont, Layout = Place(x, y, width, 38) });
            button.Activated = _ => action();
            return button;
        }

        private static UiLayoutSpec Place(float x, float y, float width, float height) => UiLayoutSpec.Absolute(x, y, width, height);

        private void Report(string control, string value) => app.Report(control, value);

        public void Dispose()
        {
            ResetLesson();
            panelImage?.Dispose();
            sampleImage?.Dispose();
        }
    }
}
