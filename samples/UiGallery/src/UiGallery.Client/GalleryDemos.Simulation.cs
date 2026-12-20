using Beacon.Simulation;
using WindEngine.App;
using WindEngine.Display;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using static WindEngine.Samples.UiGallery.GalleryStyle;

namespace WindEngine.Samples.UiGallery;

internal sealed partial class GalleryDemos
{
    private void FramePreview(UiPanelNode area)
    {
        var elapsed = Slider(area, "送入调度器的毫秒数", 1, 200, 40);
        elapsed.Layout = UiLayoutSpec.Bottom(16, 8, 16, 40);
        var clock = new FrameScheduler();
        var status = LessonLabel(area, "", 12, 76, smallFont);
        int steps = 0;
        void Advance()
        {
            // An independent scheduler makes each experiment start with an empty accumulator.
            clock = new FrameScheduler();
            steps = 0;
            clock.Advance(TimeSpan.FromMilliseconds(elapsed.Value), _ => steps++);
            status.Text = $"{elapsed.Value:0} ms    /    更新 {steps} 次    /    插值 {clock.Interpolation:0.00}\n" +
                $"步长 {clock.Step.TotalMilliseconds:0.00} ms    /    丢弃 {clock.DroppedTime.TotalMilliseconds:0.0} ms";
        }
        elapsed.ValueChanged += (_, _) => Advance();
        Advance();
        area.Add(new LessonCanvas((g, b) =>
        {
            int cell = Math.Max(1, (b.Width - 32) / (clock.MaxUpdatesPerFrame + 1));
            int y = b.Y + b.Height / 2;
            for (int i = 0; i <= clock.MaxUpdatesPerFrame; i++)
            {
                g.Color = i < steps ? Accent : Border;
                g.FillRect(b.X + 16 + cell * i, y - 22, cell - 3, 44);
            }
            g.Color = new Color(0xffb980);
            g.FillRect(b.X + 16 + cell * steps, y - 22, (int)((cell - 3) * clock.Interpolation), 44);
            g.Color = Muted;
            g.Font = smallFont;
            g.DrawString("绿色为完整步，橙色为余量", b.X + 16, y + 58);
        }) { Layout = UiLayoutSpec.Stretch(0, 83, 0, 60) });
    }

    private void ViewportPreview(UiPanelNode area)
    {
        ScreenScaleMode[] modes = [ScreenScaleMode.Fit, ScreenScaleMode.Expand, ScreenScaleMode.Cover, ScreenScaleMode.Stretch];
        var mode = Selector(area, "画面适配策略", modes.Select(m => m.ToString()));
        var ratio = Slider(area, "窗口宽高比", .6, 2.6, 1.25);
        ratio.Layout = UiLayoutSpec.Bottom(12, 7, 110, 40);
        var value = Label(area, "", UiLayoutSpec.BottomRight(12, 7, 86, 40), smallFont, Ink);
        ratio.ValueChanged += (_, v) => value.Text = $"{v:0.00} : 1";
        value.Text = $"{ratio.Value:0.00} : 1";
        area.Add(new LessonCanvas((g, b) =>
        {
            int h = Math.Max(1, Math.Min(b.Height, (int)(b.Width / ratio.Value)));
            int w = Math.Max(1, (int)(h * ratio.Value));
            int x = b.X + (b.Width - w) / 2, y = b.Y + (b.Height - h) / 2;
            var viewport = Viewport.Create(w, h, 320, 180, new(modes[mode.SelectedIndex]));
            using var scope = g.Borrow();
            var pen = scope.Graphics;
            pen.ClipRect(x, y, w, h);
            pen.Translate(x, y);
            pen.Color = Color.Black;
            pen.FillRect(0, 0, w, h);
            pen.Color = Selection;
            pen.FillRect(viewport.Transform.LogicalToPixelBounds(viewport.LogicalBounds));
            pen.Color = new Color(0x28517a);
            pen.FillRect(viewport.Transform.LogicalToPixelBounds(new(0, 0, 320, 180)));
            pen.Color = Accent;
            pen.DrawRect(viewport.Transform.LogicalToPixelBounds(new(5, 5, 310, 170)));
            var from = viewport.Transform.LogicalToPixels(220, 90);
            for (int i = 1; i <= 64; i++)
            {
                (float sin, float cos) = MathF.SinCos(i * MathF.Tau / 64);
                var to = viewport.Transform.LogicalToPixels(160 + 60 * cos, 90 + 60 * sin);
                pen.DrawLine((int)from.X, (int)from.Y, (int)to.X, (int)to.Y);
                from = to;
            }
        }) { Layout = UiLayoutSpec.Stretch(12, 62, 12, 58) });
    }

    private void DevicePreview(UiPanelNode area)
    {
        var driver = app.Render.GraphicsDriver;
        string State(bool available) => available ? "可用" : "未提供";
        var target = DisplayImage(area, null);
        target.Layout = UiLayoutSpec.Stretch(12, 120, 12, 62);
        LessonLabel(area, $"{app.Render.RenderDevice.RenderEffectBackend}    /    静态网格 {State(driver is IStaticMeshDevice)}\n" +
            $"GPU 蒙皮 {State(driver is ISkinnedMeshDevice)}    /    动态网格 {State(driver is IDynamicMeshDevice)}\n" +
            $"计算存储纹理 {State(app.Render.ComputeDevice?.SupportsStorageImages == true)}", 4, 84, smallFont);
        var result = LessonLabel(area, "", 86, 32, smallFont);
        var plain = Keep(app.Render.CreateSceneRenderTarget(128, 48));
        var msaa = Keep(app.Render.CreateSceneRenderTarget(128, 48, enableMsaa: true));
        bool dirty = false;
        void Select(bool enabled)
        {
            var current = enabled ? msaa : plain;
            target.Image = current;
            dirty = true;
            result.Text = $"请求 {(enabled ? 4 : 1)}×    /    实际 {current.ActualSampleCount}×";
        }
        Footer(area, "普通目标", () => Select(false), "请求 4× MSAA", () => Select(true));
        Select(false);
        drawLesson = () =>
        {
            if (!dirty) return;
            DrawTarget(target.Image == msaa ? msaa : plain, g =>
            {
                g.Color = Accent;
                g.PolyFill([new(4, 42), new(120, 4), new(88, 42)], 3, false);
            });
            dirty = false;
        };
    }

    private void TexturePreview(UiPanelNode area)
    {
        EnsureImages();
        bool linear = false;
        var zoom = Slider(area, "放大倍数", 4, 18, 12);
        var toggle = BottomButton(area, "用线性", () => { });
        toggle.Activated = _ =>
        {
            linear = !linear;
            toggle.Text = linear ? "用最近邻" : "用线性";
        };
        SetCanvas(area, (g, b) =>
        {
            float scale = (float)zoom.Value;
            var matrix = Transform2D.Identity;
            matrix.Scale(scale, scale);
            g.DrawImageTransformHelper(sampleImage, ref matrix, new Rect(23, 22, 10, 10),
                b.X + b.Width / 2, b.Y + (b.Height + 28) / 2, linear);
            g.Font = smallFont;
            g.Color = Ink;
            g.DrawString($"10 × 10   /   {scale:0}×   /   {(linear ? "线性" : "最近邻")}", b.X + 16, b.Y + 27);
        });
    }

    private void RoutingPreview(UiPanelNode area)
    {
        bool menu = false, held = false, pending = false;
        double flight = 0;
        int jumps = 0;
        var status = LessonLabel(area, "等待跳跃", 4, 42, smallFont);
        void Jump()
        {
            if (menu)
                status.Text = "菜单已接管，跳跃被拦截";
            else if (flight <= 0)
                pending = true;
        }
        void OnInput(InputEvent input)
        {
            if (input.Kind == InputEventKind.Reset)
                held = pending = false;
            if (input.Kind != InputEventKind.Keyboard || input.KeyboardState is not { } keyboardState) return;
            bool down = !keyboardState.IsKeyUp(KeyCode.Space);
            if (down && !held && !input.HandledByUI) Jump();
            held = down;
        }
        app.Input.EventReceived += OnInput;
        releaseLesson = () => app.Input.EventReceived -= OnInput;
        updateLesson = seconds =>
        {
            if (pending)
            {
                pending = false;
                flight = 1;
                status.Text = $"已消费跳跃动作    /    {++jumps} 次";
            }
            if (!menu) flight = Math.Max(0, flight - seconds * 1.6);
        };
        SetCanvas(area, (g, b) =>
        {
            int ground = b.Y + b.Height - 34;
            g.Color = Border;
            g.FillRect(b.X + 16, ground, b.Width - 32, 2);
            g.Color = menu ? Muted : Accent;
            int height = (int)(4 * flight * (1 - flight) * (b.Height - 118));
            g.FillRect(b.X + b.Width / 2 - 18, ground - height - 36, 36, 36);
        });
        Footer(area, "跳跃", Jump, "开关菜单", () =>
        {
            pending = false;
            menu = !menu;
            status.Text = menu ? "菜单已打开，暂停玩法" : "菜单已关闭，恢复玩法";
        });
    }

    private void TestPreview(UiPanelNode area)
    {
        var rate = Selector(area, "每秒更新次数", ["30 Hz", "60 Hz", "120 Hz"]);
        var status = LessonLabel(area, "", 62, 148, smallFont);
        var bar = area.Add(new UiProgressBarNode { Layout = UiLayoutSpec.Top(16, 222, 16, 10), FillColor = Accent });
        void Run()
        {
            int hz = 30 << rate.SelectedIndex;
            double position = .5;
            int passed = 0;
            string Check(int direction, int count, double expected)
            {
                for (int i = 0; i < count; i++)
                    position = PlayerMotion.Move(position, direction, 1d / hz);
                bool pass = Math.Abs(position - expected) < .000001;
                if (pass) passed++;
                return $"{position:0.000}    {(pass ? "通过" : "失败")}";
            }
            status.Text = $"右移半秒    {Check(1, hz / 2, .775)}\n松开按键    {Check(0, hz, .775)}\n" +
                $"抵达右边    {Check(1, hz, .93)}\n抵达左边    {Check(-1, hz * 2, .07)}";
            bar.Value = passed / 4f;
            Report("PlayerMotion", $"{hz} Hz · {passed}/4");
        }
        rate.SelectionChanged += (_, _) => Run();
        Run();
    }

    private UiComboBoxNode Selector(UiPanelNode area, string label, IEnumerable<string> options)
    {
        var selector = area.Add(new UiComboBoxNode
        {
            Layout = UiLayoutSpec.Top(14, 10, 14, 40), Font = smallFont, AccessibleName = label,
            NormalColor = Border, HoverColor = Hover, FocusColor = Accent
        });
        selector.SetItems(options, 0);
        return selector;
    }
}
