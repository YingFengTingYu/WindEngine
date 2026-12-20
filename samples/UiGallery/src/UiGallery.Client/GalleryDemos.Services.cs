using WindEngine.Audio.Playback;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using static WindEngine.Samples.UiGallery.GalleryStyle;

namespace WindEngine.Samples.UiGallery;

internal sealed partial class GalleryDemos
{
    private void FocusPreview(UiPanelNode area)
    {
        var info = LessonLabel(area, "选择下方按钮，观察焦点。", 8, 96, smallFont);
        UiNode last = null;
        UiPoint lastPoint = UiPoint.Zero;
        string[] labels = ["恢复游戏", "切换装备", "返回营地"];
        for (int i = 0; i < labels.Length; i++)
        {
            string name = labels[i];
            var item = ActionButton(area, name, bodyFont, UiLayoutSpec.Top(16, 112 + i * 56, 16, 44), () => Report("激活", name));
            item.AccessibleName = $"暂停菜单 · {name}";
        }
        updateLesson = _ =>
        {
            var focus = app.UI.ScreenInputRouter.FocusedNode;
            if (focus != null && !area.ContainsNode(focus)) focus = null;
            var point = focus?.LocalToRoot(UiPoint.Zero) ?? UiPoint.Zero;
            if (focus == last && point == lastPoint) return;
            last = focus;
            lastPoint = point;
            info.Text = focus == null ? "焦点在预览区外" :
                $"{focus.GetAccessibilityInfo().Name}\n根坐标 ({point.X:0}, {point.Y:0})";
        };
    }

    private void ResidencyPreview(UiPanelNode area)
    {
        var sprite = new GalleryResources(app.Resources).Beacon;
        var leases = new Stack<ResourceLease<Image>>();
        var image = DisplayImage(area, null);
        image.Layout = UiLayoutSpec.Stretch(12, 82, 12, 58);
        var info = LessonLabel(area, "", 6, 72, smallFont);
        void Refresh()
        {
            image.Image = leases.TryPeek(out var current) ? current.Value : null;
            var snapshot = sprite.CaptureResidency();
            var stats = snapshot.Statistics;
            string state = !snapshot.IsLoaded ? "已卸载" : !snapshot.IsTextureResident ? "设备未驻留" :
                $"纹理 {snapshot.ResidentTextureBytes / 1024.0:0.#} KiB";
            var level = app.Resources.DiagnosticsLevel;
            string counts = level == ResourceDiagnosticsLevel.Off ? "统计已关闭" :
                $"加载 {stats.LoadCount}    复用 {stats.ReuseCount}";
            string timing = level == ResourceDiagnosticsLevel.Detailed ?
                $"    上次加载 {stats.LastLoadTime.TotalMilliseconds:0.00} ms" : "";
            info.Text = $"租约 {snapshot.LeaseCount}    {counts}\n{state}{timing}";
            Report("CaptureResidency", $"{snapshot.Id} · 租约 {snapshot.LeaseCount}");
        }
        releaseLesson = () =>
        {
            image.Image = null;
            while (leases.TryPop(out var lease)) lease.Dispose();
        };
        Footer(area, "借用一份", () =>
        {
            if (leases.Count < 2) leases.Push(sprite.Load());
            Refresh();
        }, "归还一份", () =>
        {
            if (leases.TryPop(out var lease)) lease.Dispose();
            Refresh();
        });
        leases.Push(sprite.Load());
        Refresh();
    }

    private void SpatialPreview(UiPanelNode area)
    {
        if (app.Audio == null)
        {
            PreviewMessage(area, "宿主没有提供音频输出。");
            return;
        }

        var clip = Keep(new GalleryMedia(app.Resources).Chime.Load());
        var voice = clip.Value.CreateReusableInstance();
        releaseLesson = voice.Release;
        voice.SetVolume(.5);
        var listener = new AudioListener(new(0, 0, 0), new(0, 0, -1), new(0, 1, 0));
        var horizontal = Slider(area, "声源横向位置", -4, 4, 0);
        horizontal.Step = .1;
        var distance = Slider(area, "前方距离", 1, 6, 2);
        distance.Step = .1;
        distance.Layout = UiLayoutSpec.Bottom(14, 50, 112, 40);
        var depth = Label(area, "", UiLayoutSpec.BottomRight(12, 50, 92, 40), smallFont, Ink);
        var readout = LessonLabel(area, "", 0, 52, smallFont);
        void Move()
        {
            float x = (float)horizontal.Value;
            float z = (float)distance.Value;
            voice.Apply3D(listener, new AudioEmitter(new(x, 0, -z)));
            readout.Text = $"横向 {x:0.0} m    /    直线距离 {MathF.Sqrt(x * x + z * z):0.0} m";
            depth.Text = $"前方 {z:0.0} m";
        }
        horizontal.ValueChanged += (_, _) => Move();
        distance.ValueChanged += (_, _) => Move();
        Move();
        var play = BottomButton(area, "试听", () => { });
        play.Activated = _ =>
        {
            if (voice.IsPlaying()) voice.Stop();
            else if (!voice.Play(looping: true)) Report("试听", "通道已满");
            play.Text = voice.IsPlaying() ? "停止" : "试听";
        };
        area.Add(new LessonCanvas((g, b) =>
        {
            int cx = b.X + b.Width / 2, cy = b.Y + b.Height - 10;
            double unit = Math.Min((b.Height - 20) / 6d, (b.Width - 24) / 8d);
            int x = cx + (int)(horizontal.Value * unit), y = cy - (int)(distance.Value * unit);
            g.Color = Border;
            g.DrawLine(cx, b.Y, cx, cy);
            g.DrawLine(cx, cy, x, y);
            g.Color = Ink;
            g.FillRect(cx - 6, cy - 6, 12, 12);
            g.Color = Accent;
            g.FillRect(x - 7, y - 7, 14, 14);
            if (voice.IsPlaying()) g.DrawRect(new Rect(x - 11, y - 11, 22, 22));
        }) { Layout = UiLayoutSpec.Stretch(8, 52, 8, 96) });
    }

    private void MixerPreview(UiPanelNode area)
    {
        if (app.Audio == null)
        {
            PreviewMessage(area, "当前宿主未启用音频输出。");
            return;
        }
        double saved = app.Audio.MusicVolume;
        var music = Keep(new GalleryMedia(app.Resources).Theme.Load()).Value;
        releaseLesson = () =>
        {
            music.Stop();
            app.Audio.MusicVolume = saved;
        };
        var master = Slider(area, "音乐总音量", 0, 100, 50);
        var track = Slider(area, "曲目音量", 0, 100, 60);
        master.Layout = UiLayoutSpec.Top(16, 48, 16, 38);
        track.Layout = UiLayoutSpec.Top(16, 128, 16, 38);
        var first = LessonLabel(area, "", 12, 32, smallFont);
        var second = LessonLabel(area, "", 92, 32, smallFont);
        var result = LessonLabel(area, "", 178, 58, smallFont);
        void Refresh()
        {
            app.Audio.MusicVolume = master.Value / 100;
            music.SetVolume(track.Value / 100);
            first.Text = $"音乐总音量   {master.Value:0}%";
            second.Text = $"曲目音量   {track.Value:0}%";
            result.Text = $"合成增益   {master.Value * track.Value / 100:0.#}%";
        }
        master.ValueChanged += (_, _) => Refresh();
        track.ValueChanged += (_, _) => Refresh();
        Footer(area, "播放音乐", () => music.Play(loop: true), "停止", music.Stop);
        Refresh();
    }

    private void AsyncPreview(UiPanelNode area)
    {
        var sprite = new GalleryResources(app.Resources).Beacon;
        var image = DisplayImage(area, null);
        image.Layout = UiLayoutSpec.Stretch(14, 83, 14, 63);
        var status = LessonLabel(area, "等待加载", 8, 46, smallFont);
        var progress = area.Add(new UiProgressBarNode { Layout = UiLayoutSpec.Top(16, 60, 16, 9), FillColor = Accent });
        CancellationTokenSource pending = null;
        ResourceLease<Image> lease = null;
        void Clear()
        {
            pending?.Cancel();
            pending = null;
            image.Image = null;
            lease?.Dispose();
            lease = null;
            progress.Value = 0;
        }
        releaseLesson = Clear;
        async Task Load()
        {
            Clear();
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(app.Loop.Lifetime);
            pending = operation;
            var token = operation.Token;
            try
            {
                // Make cancellation observable even if the local sprite is already cached.
                status.Text = "模拟等待资源包…";
                for (int i = 1; i <= 20; i++)
                {
                    await Task.Delay(100, token);
                    token.ThrowIfCancellationRequested();
                    progress.Value = i / 21f;
                }
                var loaded = await sprite.LoadAsync(token);
                if (token.IsCancellationRequested)
                {
                    loaded.Dispose();
                    return;
                }
                lease = loaded;
                image.Image = lease.Value;
                progress.Value = 1;
                status.Text = $"已加载    /    Loop.CheckAccess() = {app.Loop.CheckAccess()}";
                Report("LoadAsync", sprite.Id.ToString());
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) status.Text = error.Message;
            }
            finally
            {
                if (pending == operation) pending = null;
            }
        }
        Footer(area, "开始加载", () => _ = Load(), "取消并清空", () =>
        {
            Clear();
            status.Text = "任务已清空";
            Report("取消", sprite.Id.ToString());
        });
    }

    private void HostPreview(UiPanelNode area)
    {
        var status = LessonLabel(area, "", 10, 224, smallFont);
        var previous = app.Viewport;
        var previousSafe = app.SafeAreaBounds;
        bool active = app.IsActive;
        void Refresh()
        {
            var viewport = previous = app.Viewport;
            var safe = previousSafe = app.SafeAreaBounds;
            active = app.IsActive;
            status.Text = $"绘制像素    {viewport.PixelWidth} × {viewport.PixelHeight}\n" +
                $"逻辑画面    {viewport.LogicalBounds.Width:0} × {viewport.LogicalBounds.Height:0}\n" +
                $"安全区    ({safe.X:0}, {safe.Y:0})   {safe.Width:0} × {safe.Height:0}\n" +
                $"窗口    {(active ? "活动" : "失活")}\n通知    {app.Notifications.Delivery}\n" +
                $"麦克风接口    {(app.Microphone.IsSupported ? "可用" : "不可用")}";
        }
        updateLesson = _ =>
        {
            if (previous != app.Viewport || previousSafe != app.SafeAreaBounds || active != app.IsActive) Refresh();
        };
        Footer(area, "刷新状态", Refresh, "视口实验", () => app.SelectDemo("viewport"));
        Refresh();
    }

    private void ExtensionPreview(UiPanelNode area)
    {
#if WIND_GALLERY_SPINE
        const bool spine = true;
#else
        const bool spine = false;
#endif
        (string Name, string Package, bool Ready, string Id)[] modules =
        [
            ("静态模型", "Models", app.Render.GraphicsDriver is IStaticMeshDevice, "models"),
            ("Spine 骨骼", "Animation.Spine", spine, "spine"),
            ("Cocos 粒子", "Particles.Cocos", true, "particles"),
            ("托管视频", "Video.Managed", app.Videos.Backend != null, "video")
        ];
        var select = Selector(area, "可选模块", modules.Select(module => module.Name));
        var info = LessonLabel(area, "", 64, 146, smallFont);
        void Refresh()
        {
            var module = modules[select.SelectedIndex];
            info.Text = $"WindEngine.{module.Package}\n" +
                (module.Ready ? "当前构建已接入该模块" : "当前构建或后端缺少所需支持");
        }
        select.SelectionChanged += (_, _) => Refresh();
        Refresh();
        Footer(area, "打开对应课程", () => app.SelectDemo(modules[select.SelectedIndex].Id),
            "模组与热更新", () => app.SelectDemo("mods"));
    }
}
