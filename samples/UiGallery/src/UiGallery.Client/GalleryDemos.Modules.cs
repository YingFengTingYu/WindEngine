using WindEngine.Video;
using WindEngine.Input;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System.Text;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.Samples.UiGallery;

internal sealed partial class GalleryDemos
{
    private void UiPreview(UiPanelNode area)
    {
        var panel = area.Add(new UiStackPanelNode
        {
            Layout = UiLayoutSpec.Stretch(16, 16, 16, 16),
            Orientation = UiOrientation.Vertical, Spacing = 12,
            HorizontalContentAlignment = UiHorizontalAlignment.Stretch
        });
        int count = 0;
        var value = Label(panel, "已点击 0 次", new UiLayoutSpec { Height = 54 }, titleFont, Color.White);
        var button = panel.Add(new UiButtonNode
        {
            Text = "发送信号", Font = bodyFont, Layout = new UiLayoutSpec { Height = 48 },
            AccessibleName = "发送信号并增加计数"
        });
        button.Activated = _ =>
        {
            value.Text = $"已点击 {++count} 次";
            Report("Activated", value.Text);
        };
        panel.Add(new UiButtonNode
        {
            Text = "清零", Font = bodyFont, Layout = new UiLayoutSpec { Height = 42 },
            Activated = _ => { count = 0; value.Text = "已点击 0 次"; }
        });
    }

    private void ResourcePreview(UiPanelNode area)
    {
        var sprite = new GalleryResources(app.Resources).Beacon;
        ResourceLease<Image> lease = null;
        var image = DisplayImage(area, null);
        image.Layout = UiLayoutSpec.Stretch(24, 56, 24, 62);
        var label = LessonLabel(area, sprite.Id.ToString(), 16, 38);
        void Release()
        {
            image.Image = null;
            lease?.Dispose();
            lease = null;
        }
        void Load()
        {
            lease ??= sprite.Load();
            image.Image = lease.Value;
            label.Text = $"{sprite.Id} · {lease.Value.GetWidth()}×{lease.Value.GetHeight()}";
            Report("Load", sprite.Id.ToString());
        }
        releaseLesson = Release;
        Footer(area, "加载贴图", Load, "释放租约", () =>
        {
            Release();
            label.Text = $"{sprite.Id} · 已释放";
            Report("Dispose", sprite.Id.ToString());
        });
        Load();
    }

    private void LocalizationPreview(UiPanelNode area)
    {
        var assets = new GalleryResources(app.Resources);
        var original = app.Resources.Selection;
        var localization = Keep(new Localization(app.Resources));
        var badge = Keep(assets.Badge.Bind());
        var preview = area.Add(new UiImageNode { Layout = Place(18, 220, 64, 64) });
        var selection = LessonLabel(area, "", 286, 60, smallFont);
        releaseLesson = () => app.Resources.Select(original);
        var headline = LessonLabel(area, "", 60, 42, titleFont);
        var help = LessonLabel(area, "", 106, 60);
        var missing = LessonLabel(area, "", 172, 45, smallFont);
        string[] cultures = ["zh-CN", "en", "ja"];
        void Select(int index)
        {
            localization.SetCulture(cultures[index], assets.Messages.Id);
            preview.Image = badge.Value;
            var match = app.Resources.Match(assets.Badge.Id);
            var memory = assets.Badge.CaptureResidency();
            selection.Text = $"{match.Id.Name} · {match.Variant?.Locale ?? "通用"} · {match.Variant?.Scale}×" +
                $" · {match.Fallback} · 载荷 {memory.RetainedPayloadBytes} B · 显存 {memory.ResidentTextureBytes} B";
            headline.Text = localization.Translate("TITLE");
            help.Text = localization.Translate("HELP");
            missing.Text = $"缺少 MISSING 的翻译 → {localization.Translate("MISSING")}";
            Report("Culture", localization.Culture);
        }
        var language = area.Add(new UiComboBoxNode
        {
            Font = bodyFont, Layout = UiLayoutSpec.Top(16, 12, 16, 42),
            AccessibleName = "选择文字和图片语言"
        });
        language.SetItems(["简体中文", "English", "日本語"], 0);
        language.SelectionChanged += (_, index) => Select(index);
        Select(0);
    }

    private void InputPreview(UiPanelNode area)
    {
        var keyboard = LessonLabel(area, "键盘：等待按键", 18, 52);
        var pointer = LessonLabel(area, "指针：移动鼠标或触摸画面", 76, 90);
        var pad = LessonLabel(area, "手柄：等待设备", 170, 66);
        BottomButton(area, "测试", () => Report("Activated", "UI 按钮已激活"));
        void ShowInput(InputEvent input)
        {
            if (input.Kind == InputEventKind.Reset)
            {
                keyboard.Text = "键盘：输入已重置";
                pointer.Text = "指针：输入已重置";
                Report("Reset", "清除操作状态");
                return;
            }
            if (input.Kind == InputEventKind.Keyboard && input.KeyboardState is { } keyboardState)
            {
                var keys = keyboardState.PressedKeys;
                keyboard.Text = keys.Count == 0 ? "键盘：已松开" : $"键盘：{string.Join(" + ", keys)}";
                Report("Keyboard", keyboard.Text);
            }
            if (input.Kind is InputEventKind.Mouse or InputEventKind.Touch)
            {
                bool mouse = input.Kind == InputEventKind.Mouse;
                var pixels = mouse ? input.MouseState.Position : input.TouchState.Position;
                var logical = input.LogicalPosition;
                string device = mouse ? (input.MouseState.AnyButtonPressed ? "鼠标按下" : "鼠标")
                    : $"触点 {input.TouchState.Id} {input.TouchState.State}";
                pointer.Text = $"{device}　像素 ({pixels.X:0}, {pixels.Y:0})\n" +
                    $"逻辑 ({logical.X:0.0}, {logical.Y:0.0})　UI {(input.HandledByUI ? "已处理" : "未处理")}";
            }
            if (input.Kind == InputEventKind.CancelMouse)
                pointer.Text = "鼠标操作已取消";
        }
        app.Input.EventReceived += ShowInput;
        releaseLesson = () => app.Input.EventReceived -= ShowInput;
        updateLesson = _ =>
        {
            var primary = app.Input.Gamepads[0];
            string next = primary.IsConnected && !primary.IsKeyboard
                ? $"手柄：{primary.DisplayType} · {primary.Buttons}\n左摇杆 {primary.LeftStick.X:0.00}，{primary.LeftStick.Y:0.00}"
                : "手柄：席位 1 尚未连接";
            if (pad.Text != next)
                pad.Text = next;
        };
    }

    private void AudioPreview(UiPanelNode area)
    {
        if (app.Audio == null)
        {
            PreviewMessage(area, "宿主没有可用的音频设备。请检查设备输出，或在启用了音频的宿主上打开此页。");
            return;
        }
        var assets = new GalleryMedia(app.Resources);
        var clip = Keep(assets.Chime.Load());
        var voice = clip.Value.CreateReusableInstance();
        releaseLesson = voice.Release;
        var music = Keep(assets.Theme.Load()).Value;
        var musicStatus = LessonLabel(area, "音乐尚未播放", 69, 56);
        var progress = area.Add(new UiProgressBarNode
        {
            Layout = UiLayoutSpec.Top(16, 132, 16, 10), AccessibleName = "音乐播放进度"
        });
        var volume = Slider(area, "音效和音乐音量", 0, 100, 65);
        LessonLabel(area, "音量", 150, 30, smallFont);
        volume.Layout = UiLayoutSpec.Top(16, 178, 16, 38);
        void Play(int pan)
        {
            voice.Stop();
            voice.SetPan(pan);
            voice.SetVolume(volume.Value / 100);
            bool playing = voice.Play(looping: false);
            Report("音效", playing ? (pan < 0 ? "左声道" : "右声道") : "没有可用的播放通道");
        }
        area.Add(new UiButtonNode
        {
            Text = "左声道音效", Font = bodyFont, Layout = HalfButton(0, .5f, 14),
            Activated = _ => Play(-5000)
        });
        area.Add(new UiButtonNode
        {
            Text = "右声道音效", Font = bodyFont, Layout = HalfButton(.5f, 1, 14),
            Activated = _ => Play(5000)
        });
        Footer(area, "播放／暂停音乐", () =>
        {
            music.SetVolume(volume.Value / 100);
            if (music.IsPaused) music.Resume();
            else if (music.IsPlaying) music.Pause();
            else music.Play();
        }, "停止音乐", music.Stop);
        volume.ValueChanged += (_, value) =>
        {
            voice.SetVolume(value / 100);
            music.SetVolume(value / 100);
        };
        updateLesson = _ =>
        {
            string next = music.IsPaused ? $"音乐已暂停　{music.Position.TotalSeconds:0.0}s"
                : music.IsPlaying ? $"音乐播放中　{music.Position.TotalSeconds:0.0}s"
                : "音乐尚未播放";
            if (musicStatus.Text != next)
                musicStatus.Text = next;
            progress.Value = music.Duration > TimeSpan.Zero ? (float)(music.Position / music.Duration) : 0;
        };
    }

    private void StoragePreview(UiPanelNode area)
    {
        var storage = app.Storage?.UserData;
        if (storage == null)
        {
            PreviewMessage(area, "当前宿主没有提供玩家存储。");
            return;
        }
        const string file = "tutorial/beacon-name.txt";
        var edit = area.Add(new UiTextInputNode
        {
            Font = bodyFont, Layout = UiLayoutSpec.Top(16, 26, 16, 44),
            Placeholder = "给信标起个名字", AccessibleName = "存档中的信标名字"
        });
        var result = LessonLabel(area, "", 88, 70);
        void Read()
        {
            byte[] bytes = storage.Read(file);
            edit.Text = bytes == null ? "" : Encoding.UTF8.GetString(bytes);
            result.Text = bytes == null ? "还没有存档。" : $"已读取 {bytes.Length} 字节";
        }
        Footer(area, "保存", () =>
        {
            byte[] bytes = Encoding.UTF8.GetBytes(edit.Text);
            if (bytes.Length > 1024)
            {
                result.Text = "名字最多占 1024 字节，请缩短后再保存。";
                return;
            }
            storage.Write(file, bytes);
            result.Text = $"已保存 {bytes.Length} 字节";
            Report("UserData", file);
        }, "读取", Read);
        Read();
    }

    private void VideoPreview(UiPanelNode area)
    {
        var node = area.Add(new UiVideoNode { Layout = UiLayoutSpec.Stretch(10, 9, 10, 78) });
        var loading = LessonLabel(area, "正在加载视频…", 14, 170);
        StartPreviewVideo(node, loading, player =>
        {
            var status = Label(area, "", UiLayoutSpec.Bottom(12, 45, 12, 28), smallFont, muted);
            Footer(area, "播放／暂停", () =>
            {
                if (player.State == VideoPlaybackState.Playing)
                    player.Pause();
                else
                    player.Play();
                Report("VideoPlayer", player.State.ToString());
            }, "回到开头", () =>
            {
                player.Seek(TimeSpan.Zero);
                Report("Seek", "0 秒");
            });
            updateLesson = _ =>
            {
                string playback = player.State == VideoPlaybackState.Failed
                    ? $"视频播放失败：{player.Error?.Message}"
                    : $"{player.State} · {player.Position.TotalSeconds:0.0} / {player.Duration.TotalSeconds:0.0} s";
                if (status.Text != playback)
                    status.Text = playback;
            };
        });
    }

    private void StartPreviewVideo(UiVideoNode node, UiLabelNode loading, Action<VideoPlayer> onReady)
    {
        var lifetime = new CancellationTokenSource();
        var cancellation = lifetime.Token;
        releaseLesson += () =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
        _ = LoadPreviewVideoAsync(node, loading, onReady, cancellation);
    }

    private async Task LoadPreviewVideoAsync(UiVideoNode node, UiLabelNode loading, Action<VideoPlayer> onReady,
        CancellationToken cancellation)
    {
        IDisposable bundle = null;
        try
        {
            // The browser must download and retain the bytes before the engine can open streams.
            if (app.PrepareVideoBundle is { } prepare)
                bundle = await prepare(cancellation);
            cancellation.ThrowIfCancellationRequested();
            var player = app.Videos.Open(app.Resources.Get<VideoClip>(new ResourceId("ui.gallery.media", "PreviewClip")));
            node.Player = player;
            player.IsLooping = true;
            onReady(player);
            loading.Visible = false;
            if (bundle != null)
            {
                Keep(bundle);
                bundle = null;
            }
            Keep(node);
            // UiVideoNode starts a ready player during the next UI update.
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested || app.Loop.Lifetime.IsCancellationRequested)
        {
            // Leaving or resetting the lesson cancels the previous load.
        }
        catch (Exception error)
        {
            if (cancellation.IsCancellationRequested)
                return;
            node.Player = null;
            loading.Text = "视频加载失败，点「重置演示」重试。";
            loading.TextColor = accent;
            Report("视频加载失败", error.Message);
        }
        finally
        {
            bundle?.Dispose();
        }
    }

    private UiLabelNode LessonLabel(UiPanelNode area, string text, float top, float height, Font font = null)
    {
        var label = Label(area, text, UiLayoutSpec.Top(16, top, 16, height),
            font ?? bodyFont, Color.White);
        label.Wrapping = UiTextWrapping.Wrap;
        return label;
    }

    private void PreviewMessage(UiPanelNode area, string text) => LessonLabel(area, text, 14, 170);

    private void FooterLabel(UiPanelNode area, string text) =>
        Label(area, text, UiLayoutSpec.Bottom(12, 8, 12, 40), smallFont, muted);

    private UiSliderNode Slider(UiPanelNode area, string label, double min, double max, double value) =>
        area.Add(new UiSliderNode
        {
            AccessibleName = label, Layout = UiLayoutSpec.Bottom(14, 8, 112, 40),
            Minimum = min, Maximum = max, Value = value, Step = max - min <= 4 ? .05 : 1
        });

    private UiButtonNode BottomButton(UiPanelNode area, string text, Action action) => area.Add(new UiButtonNode
    {
        Text = text, Font = bodyFont, Activated = _ => action(),
        Layout = UiLayoutSpec.BottomRight(12, 7, 88, 40)
    });

    private static UiLayoutSpec HalfButton(float left, float right, float top) => new()
    {
        AnchorMin = new(left, 0), AnchorMax = new(right, 0), Height = 40,
        Margin = new UiThickness(8, top, 8, 0)
    };

    private void Footer(UiPanelNode area, string leftText, Action left, string rightText, Action right)
    {
        AddButton(0, .5f, leftText, left);
        AddButton(.5f, 1, rightText, right);
        void AddButton(float leftEdge, float rightEdge, string text, Action action) => area.Add(new UiButtonNode
        {
            Text = text, Font = smallFont, Activated = _ => action(),
            Layout = new UiLayoutSpec
            {
                AnchorMin = new(leftEdge, 1), AnchorMax = new(rightEdge, 1), Height = 40,
                VerticalAlignment = UiVerticalAlignment.Bottom, Margin = new UiThickness(8, 0, 8, 7)
            }
        });
    }
}
