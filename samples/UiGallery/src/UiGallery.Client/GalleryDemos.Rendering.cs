#if WIND_GALLERY_SPINE
using WindEngine.Animation.Spine;
#endif
using WindEngine.Input;
using WindEngine.Animation;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine.Particles.Cocos;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;
using Beacon.Client;
using Beacon.Simulation;
using NumericsVector3 = System.Numerics.Vector3;

namespace WindEngine.Samples.UiGallery;

internal sealed partial class GalleryDemos
{
    private static readonly Color stageColor = new(13, 26, 43);
    private const int targetWidth = 480;
    private const int targetHeight = 270;
    private readonly List<IDisposable> lessonResources = [];
    private Action releaseLesson;
    private Action<double> updateLesson;
    private Action drawLesson;

    internal void Draw() => drawLesson?.Invoke();

    private void ResetLesson()
    {
        updateLesson = null;
        drawLesson = null;
        releaseLesson?.Invoke();
        releaseLesson = null;
        for (int i = lessonResources.Count - 1; i >= 0; i--)
            lessonResources[i].Dispose();
        lessonResources.Clear();
    }

    private T Keep<T>(T resource) where T : IDisposable
    {
        lessonResources.Add(resource);
        return resource;
    }

    private void BuildLesson(UiPanelNode area, string id)
    {
        switch (id)
        {
            case "start-2d": FirstGamePreview(area); break;
            case "start-3d":
            case "drawing-3d": MeshPreview(area); break;
            case "drawing-2d": SpritePreview(area); break;
            case "models": ModelsPreview(area); break;
            case "render-target": RenderTargetPreview(area); break;
            case "compute": ComputePreview(area); break;
            case "animation": AnimationPreview(area); break;
            case "spine": SpinePreview(area); break;
            case "particles": ParticlePreview(area); break;
            case "ui": UiPreview(area); break;
            case "resources": ResourcePreview(area); break;
            case "localization": LocalizationPreview(area); break;
            case "input": InputPreview(area); break;
            case "audio": AudioPreview(area); break;
            case "video": VideoPreview(area); break;
            case "storage": StoragePreview(area); break;
            case "introduction": FirstGamePreview(area); break;
            case "game-loop": FramePreview(area); break;
            case "viewport": ViewportPreview(area); break;
            case "effects": EffectPreview(area); break;
            case "device": DevicePreview(area); break;
            case "textures": TexturePreview(area); break;
            case "ui-lifecycle": FocusPreview(area); break;
            case "input-routing": RoutingPreview(area); break;
            case "resource-delivery": ResidencyPreview(area); break;
            case "audio-spatial": SpatialPreview(area); break;
            case "audio-formats": MixerPreview(area); break;
            case "async": AsyncPreview(area); break;
            case "testing": TestPreview(area); break;
            case "system-services": HostPreview(area); break;
            case "extensions": ExtensionPreview(area); break;
            default: throw new ArgumentOutOfRangeException(nameof(id), id, "找不到课程预览。");
        }
    }

    internal void GraphicsPreview(UiPanelNode area, GraphicsLab lab, Func<int> selection)
    {
        var frame = CreateGraphicsFrame();
        var example = lab.Examples[selection()];
        var target = Keep(app.Render.CreateSceneRenderTarget(GraphicsLabFrame.Width, GraphicsLabFrame.Height));
        area.Add(new UiImageNode { Image = target, Layout = UiLayoutSpec.Stretch(8, 8, 8, 76) });
        var change = Slider(area, example.Parameter, 0, 100, 50);
        GalleryStyle.StyleSlider(change);
        change.Layout = UiLayoutSpec.Bottom(14, 4, 14, 37);
        var caption = Label(area, "", UiLayoutSpec.Bottom(14, 41, 14, 27), smallFont, Color.White);
        bool dirty = true;
        void Refresh()
        {
            caption.Text = $"{example.Parameter} · {change.Value:0}%";
            dirty = true;
        }

        change.ValueChanged += (_, _) => Refresh();
        Refresh();
        updateLesson = _ =>
        {
            if (example != lab.Examples[selection()])
            {
                example = lab.Examples[selection()];
                change.AccessibleName = example.Parameter;
                change.SetValue(50, false);
                Refresh();
            }
        };
        drawLesson = () =>
        {
            if (!dirty)
                return;

            DrawTarget(target, g =>
            {
                g.Color = GraphicsLabFrame.Mint;
                g.Font = frame.Font;
                example.Draw(g, frame with { Amount = (float)(change.Value / 100) });
            });
            dirty = false;
        };
    }

    private GraphicsLabFrame CreateGraphicsFrame()
    {
        EnsureImages();
        var sprite = Keep(new GalleryResources(app.Resources).Beacon.Load()).Value;
        var sheet = Keep(CreateFrameSheet());
        var panel = Keep(MakeImage(24, (x, y) =>
        {
            int edge = Math.Min(Math.Min(x, 23 - x), Math.Min(y, 23 - y));
            return edge < 3 ? new Color(95, 205, 187) : edge < 6 ? new Color(30, 68, 93) : new Color(40, 68, 81);
        }));
        return new(.5f, sprite, sampleImage, sheet, panel, Keep(app.Fonts.Create(26, culture: "zh-Hant")), smallFont);
    }

    private DeviceImage CreateFrameSheet()
    {
        var sheet = MakeImage(48, (x, y) =>
        {
            int column = x / 24, row = y / 24;
            int frame = column + row * 2;
            int distance = Math.Abs(x % 24 - 11) + Math.Abs(y % 24 - 11);
            return distance < 5 + frame * 3
                ? new Color(73 + frame * 55, 220 - frame * 13, 180 - frame * 28)
                : Color.Transparent;
        });
        sheet.NumCols = 2;
        sheet.NumRows = 2;
        return sheet;
    }

    private void AnimationPreview(UiPanelNode area)
    {
        var sheet = Keep(CreateFrameSheet());
        var speed = Slider(area, "每秒播放帧数", 1, 16, 6);
        speed.Layout = UiLayoutSpec.Bottom(14, 45, 136, 34);
        var counter = Label(area, "", UiLayoutSpec.BottomRight(12, 45, 119, 34), smallFont, Color.White);
        bool playing = true;
        double cursor = 0;
        int count = sheet.GetCelCount();
        float scale = 1;
        var pulse = Tween.Sequence()
            .Append(Tween.To(1f, .82f, x => scale = x, .65, Ease.InOutSine))
            .SetLoops(-1, LoopType.Yoyo);
        releaseLesson = pulse.Dispose;
        area.Add(new LessonCanvas((g, bounds) =>
        {
            int size = Math.Min(152, Math.Min(bounds.Width, bounds.Height) - 20);
            size = (int)Math.Round(size * scale);
            if (size < 1)
                return;
            g.DrawImageCel(sheet, new Rect(bounds.X + (bounds.Width - size) / 2, bounds.Y + (bounds.Height - size) / 2,
                size, size), (int)cursor);
        }) { Layout = UiLayoutSpec.Stretch(0, 0, 0, 85) });
        Footer(area, "播放／暂停", () => playing = !playing, "下一帧", () =>
        {
            playing = false;
            cursor = ((int)cursor + 1) % count;
        });
        updateLesson = seconds =>
        {
            if (playing)
            {
                pulse.Update(seconds);
                cursor = (cursor + seconds * speed.Value) % count;
            }
            string next = $"第 {(int)cursor + 1} 帧 · {speed.Value:0} fps";
            if (counter.Text != next)
                counter.Text = next;
        };
    }

    private void FirstGamePreview(UiPanelNode area)
    {
        double position = .5;
        int direction = 0;
        void OnInput(InputEvent input)
        {
            if (input.Kind == InputEventKind.Reset)
                direction = 0;
            if (input.Kind == InputEventKind.Keyboard && input.KeyboardState is { } keyboardState)
                direction = input.HandledByUI ? 0 : (keyboardState.IsKeyUp(KeyCode.Right) ? 0 : 1)
                    - (keyboardState.IsKeyUp(KeyCode.Left) ? 0 : 1);
        }
        app.Input.EventReceived += OnInput;
        releaseLesson = () => app.Input.EventReceived -= OnInput;
        updateLesson = seconds => position = PlayerMotion.Move(position, direction, seconds);
        SetCanvas(area, (g, bounds) =>
        {
            FirstGame.Draw(g, bounds.X, bounds.Y, bounds.Width, bounds.Height, position);
            g.Color = Color.White;
            g.Font = smallFont;
            g.DrawString($"位置 {position:0.00}    /    逻辑横坐标 {position * bounds.Width:0}", bounds.X + 14, bounds.Y + 28);
        });
        Footer(area, "向左", () => { position = PlayerMotion.Move(position, -1, .14); Report("输入", "向左"); },
            "向右", () => { position = PlayerMotion.Move(position, 1, .14); Report("输入", "向右"); });
    }

    private void SpritePreview(UiPanelNode area)
    {
        Image sprite = Keep(new GalleryResources(app.Resources).Beacon.Load()).Value;
        var angle = Slider(area, "精灵旋转角度", -180, 180, 0);
        SetCanvas(area, (g, bounds) =>
        {
            int x = bounds.X + bounds.Width / 2, y = bounds.Y + bounds.Height / 2;
            g.Color = stageColor;
            g.FillRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            g.Color = new Color(34, 57, 77);
            g.DrawLine(bounds.X + 12, y, bounds.X + bounds.Width - 12, y);
            g.DrawLine(x, bounds.Y + 12, x, bounds.Y + bounds.Height - 12);
            g.Color = new Color(88, 155, 163);
            g.DrawRect(new Rect(x - 64, y - 64, 128, 128));
            var transform = Transform2D.Identity;
            transform.Scale(.53f, .53f);
            transform.RotateDeg((float)angle.Value);
            g.DrawImageTransform(sprite, ref transform, x, y);
            g.Font = smallFont;
            g.Color = Color.White;
            g.DrawString($"旋转 {angle.Value:0}°", bounds.X + 16, bounds.Y + 28);
        });
    }

    private void MeshPreview(UiPanelNode area)
    {
        if (app.Render.GraphicsDriver is not IStaticMeshDevice device)
        {
            PreviewMessage(area, "当前设备没有网格绘制接口。请选择支持 IStaticMeshDevice 的后端。");
            return;
        }
        var cube = Keep(FirstScene.CreateCube(device));
        var image = Keep(app.Render.CreateSceneRenderTarget(targetWidth, targetHeight));
        DisplayImage(area, image);
        var speed = Slider(area, "旋转速度", 0, 3, 1);
        float angle = .55f;
        bool paused = false;
        var toggle = BottomButton(area, "暂停", () => paused = !paused);
        updateLesson = seconds =>
        {
            if (!paused)
                angle = (angle + (float)(seconds * speed.Value)) % MathF.Tau;
            toggle.Text = paused ? "继续" : "暂停";
        };
        drawLesson = () => DrawTarget(image, _ => FirstScene.Draw(device, cube, (float)targetWidth / targetHeight, angle));
    }

    private void ModelsPreview(UiPanelNode area)
    {
        if (app.Render.GraphicsDriver is not IStaticMeshDevice device)
        {
            PreviewMessage(area, "当前设备无法绘制 3D 网格。");
            return;
        }
        var assets = new GalleryModels(app.Resources);
        StaticModel model = Keep(assets.BeaconModel.Load()).Value;
        bool canSkin = device is ISkinnedMeshDevice or IDynamicMeshDevice;
        var actor = canSkin ? Keep(Keep(assets.BeaconRig.Load()).Value.CreateInstance()) : null;
        var target = Keep(app.Render.CreateSceneRenderTarget(targetWidth, targetHeight));
        DisplayImage(area, target);
        bool animated = canSkin;
        float seconds = 0;
        if (canSkin)
        {
            Footer(area, "静态模型", () => { animated = false; Report("模型", "两个静态网格"); },
                "骨骼模型", () => { animated = true; Report("骨骼", $"{actor.GpuPrimitiveCount} 个 GPU 蒙皮图元"); });
        }
        else
            FooterLabel(area, "当前设备可绘制静态模型，缺少蒙皮与动态网格接口。");
        updateLesson = elapsed =>
        {
            seconds = (seconds + (float)elapsed) % 65;
            if (animated)
                actor.Sample(0, seconds);
        };
        var camera = Matrix4x4.CreateLookAt(new NumericsVector3(0, 2, 4), NumericsVector3.Zero, NumericsVector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(.78f, (float)targetWidth / targetHeight, .1f, 20f);
        drawLesson = () => DrawTarget(target, _ =>
        {
            device.ClearDepth();
            var world = Matrix4x4.CreateRotationY(seconds * .48f);
            if (animated)
                actor.Draw(world, camera);
            else
                model.Draw(world * camera);
        });
    }

    private void RenderTargetPreview(UiPanelNode area)
    {
        var plain = Keep(app.Render.CreateSceneRenderTarget(160, 120));
        var multisampled = Keep(app.Render.CreateSceneRenderTarget(160, 120, enableMsaa: true));
        area.Add(new UiImageNode { Image = plain, Layout = PreviewHalf(0, .5f) });
        area.Add(new UiImageNode { Image = multisampled, Layout = PreviewHalf(.5f, 1) });
        FooterLabel(area, $"左侧 {plain.ActualSampleCount}×　右侧请求 4×，实际 {multisampled.ActualSampleCount}×");
        float angle = 0;
        var points = new Point[3];
        updateLesson = seconds => angle = (angle + (float)seconds * .7f) % MathF.Tau;
        drawLesson = () =>
        {
            for (int i = 0; i < points.Length; i++)
            {
                (float y, float x) = MathF.SinCos(angle + i * MathF.Tau / 3);
                points[i] = new Point(80 + (int)(x * 49), 60 + (int)(y * 49));
            }
            DrawTarget(plain, DrawTriangle);
            DrawTarget(multisampled, DrawTriangle);
        };
        void DrawTriangle(DrawingContext g)
        {
            g.Color = new Color(110, 228, 195);
            g.PolyFill(points, points.Length, false);
        }
    }

    private static UiLayoutSpec PreviewHalf(float left, float right) => new()
    {
        AnchorMin = new(left, 0), AnchorMax = new(right, 1), Margin = new UiThickness(8, 12, 8, 54)
    };

    private void DrawTarget(DeviceImage target, Action<DrawingContext> draw)
    {
        using var scope = app.Render.BorrowGraphics(target);
        scope.Graphics.Clear(stageColor);
        draw(scope.Graphics);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ContourParameters
    {
        public uint Width;
        public uint Height;
        public float Time;
        public float Padding;
    }

    private void EffectPreview(UiPanelNode area)
    {
        var render = app.Render;
        if (!render.SupportsRenderEffects || render.GraphicsDriver.MaxColorTargets < 2)
        {
            PreviewMessage(area, "当前后端无法同时写入两张颜色纹理。可在离屏渲染课试用单目标。");
            return;
        }

        var definition = Keep(new RenderEffectDefinition());
        if (!definition.LoadFromMemory(ReadEffect("TwoTargets.windfx")))
            throw new InvalidDataException(definition.LastError);
        var effect = render.RenderDevice.GetEffect(definition);
        if (!effect.IsSupported)
        {
            PreviewMessage(area, "该设备缺少 TwoTargets 的适用着色器变体。");
            return;
        }

        var first = Keep(render.CreateSceneRenderTarget(240, 160));
        var second = Keep(render.CreateSceneRenderTarget(240, 160));
        area.Add(new UiImageNode { Image = first, Layout = PreviewHalf(0, .5f) });
        area.Add(new UiImageNode { Image = second, Layout = PreviewHalf(.5f, 1) });
        var sprite = Keep(new GalleryResources(app.Resources).Beacon.Load()).Value;
        EnsureImages();
        effect.SetTexture("DetailTexture", sampleImage);
        var offset = Slider(area, "两个输出共用的水平位置", 0, 100, 50);
        offset.Layout = UiLayoutSpec.Bottom(14, 8, 14, 40);
        bool dirty = true;
        offset.ValueChanged += (_, _) => dirty = true;
        drawLesson = () =>
        {
            if (!dirty) return;
            using var scope = render.BorrowGraphics(first, second);
            var g = scope.Graphics;
            g.Clear(stageColor);
            using var passes = new RenderEffectAutoState(g, effect);
            while (!passes.IsDone)
            {
                g.DrawImage(sprite, new Rect((int)offset.Value, 10, 140, 140), new Rect(0, 0, sprite.Width, sprite.Height));
                passes.NextPass();
            }
            dirty = false;
        };
    }

    private static byte[] ReadEffect(string name)
    {
        using var source = typeof(GalleryDemos).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"缺少着色器 {name}");
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        return bytes.ToArray();
    }

    private void ComputePreview(UiPanelNode area)
    {
        ComputeDevice compute = app.Render.ComputeDevice;
        string backend = app.Render.RenderDevice.RenderEffectBackend;
        if (compute?.SupportsStorageImages != true)
        {
            PreviewMessage(area, $"{backend} 当前没有 RGBA8 存储纹理计算能力。可尝试支持计算的设备或后端。");
            return;
        }
        var pipeline = Keep(compute.CreatePipeline(WindFxDocument.Read(ReadEffect("Contours.windfx")), "Contours"));
        var parameters = Keep(compute.CreateBuffer(ComputeBufferKind.Constant, Marshal.SizeOf<ContourParameters>()));
        var image = Keep(compute.CreateStorageImage(targetWidth, targetHeight));
        var bindings = Keep(compute.CreateBindings(pipeline, new("parameters", parameters), new("outputImage", image)));
        ComputeGroupSize threads = pipeline.WorkgroupSize;
        uint groupsX = (targetWidth + threads.X - 1) / threads.X;
        uint groupsY = (targetHeight + threads.Y - 1) / threads.Y;
        DisplayImage(area, image).Layout = UiLayoutSpec.Stretch(8, 8, 8, 85);
        var speed = Slider(area, "计算动画播放速度", 0, 3, 1);
        var status = Label(area, "", UiLayoutSpec.Bottom(12, 48, 12, 28), smallFont, muted);
        bool paused = false;
        bool rendered = false;
        float time = 0;
        UiButtonNode toggle = BottomButton(area, "暂停", () => paused = !paused);
        updateLesson = seconds =>
        {
            if (!paused && speed.Value > 0)
            {
                time += (float)(seconds * speed.Value);
                rendered = false;
            }
            toggle.Text = paused ? "继续" : "暂停";
            string next = $"{backend} · {groupsX}×{groupsY} 组 · {speed.Value:0.00}×";
            if (status.Text != next)
                status.Text = next;
        };
        drawLesson = () =>
        {
            if (rendered)
                return;
            var values = new ContourParameters { Width = targetWidth, Height = targetHeight, Time = time };
            compute.WriteBuffer(parameters, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref values, 1)));
            compute.Dispatch(bindings, groupsX, groupsY);
            rendered = true;
        };
    }

    private void SpinePreview(UiPanelNode area)
    {
#if WIND_GALLERY_SPINE
        if (!spineRegistered)
        {
            SpineModule.Register(app);
            app.Resources.MountAssetCatalog("ui.gallery.spine", "UiGallery.Spine.catalog");
            spineRegistered = true;
        }
        var asset = Keep(new GallerySpine(app.Resources).Beacon.Load()).Value;
        var renderer = Keep(new SpineRenderer(app.Render, app.Resources));
        var animation = asset.CreateAnimation();
        var node = area.Add(new SpineNode(animation, renderer)
        {
            Layout = new UiLayoutSpec { AnchorMin = new(.5f, .55f), AnchorMax = new(.5f, .55f) },
            AnimationScaleX = 1.65f,
            AnimationScaleY = 1.65f
        });
        animation.SetMix("idle", "hop", .15f);
        animation.SetMix("hop", "idle", .15f);
        animation.SetAnimation("idle", true);
        updateLesson = seconds => node.Update((float)seconds);
        Footer(area, "待机", () => { animation.SetAnimation("idle", true); Report("Spine", "idle"); },
            "弹跳", () => { animation.SetAnimation("hop", true); Report("Spine", "hop"); });
#else
        PreviewMessage(area, "此版本未启用 Spine。按本页命令以 -p:WindGallerySpine=true 构建后，这里会播放带骨骼的信标。");
#endif
    }

#if WIND_GALLERY_SPINE
    private bool spineRegistered;
#endif

    private void ParticlePreview(UiPanelNode area)
    {
        var definition = new ParticleDefinition
        {
            MaxParticles = 95, Life = 1.05f, LifeVariance = .34f, Angle = 90, AngleVariance = 41,
            Gravity = new(0, -136), Speed = 108, SpeedVariance = 42, StartSize = 7, StartSizeVariance = 4,
            EndSize = 1, StartSpinVariance = 120, EndSpinVariance = 360,
            StartColor = new(.45f, 1, .8f, 1), EndColor = new(1, .51f, .26f, 0)
        };
        var particles = new ParticleSystem(definition, seed: 19);
        var renderer = new ParticleRenderer(app.Render);
        SetCanvas(area, (g, bounds) =>
        {
            g.Color = stageColor;
            g.FillRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var transform = Matrix3x2.CreateScale(1, -1)
                * Matrix3x2.CreateTranslation(bounds.X + bounds.Width * .5f, bounds.Y + bounds.Height * .74f);
            renderer.Draw(g, particles, app.Render.WhiteImage, transform);
            g.Font = smallFont;
            g.Color = Color.White;
            g.DrawString($"{particles.Count} 个粒子", bounds.X + 16, bounds.Y + 28);
        });
        var rate = Slider(area, "每秒发射粒子数", 0, 100, 70);
        rate.Layout = UiLayoutSpec.Bottom(14, 46, 118, 33);
        var emission = Label(area, "", UiLayoutSpec.BottomRight(8, 46, 101, 33), smallFont, Color.White);
        void SetEmission(double value)
        {
            particles.EmissionRate = (float)value;
            emission.Text = $"{value:0} 个／秒";
        }
        rate.ValueChanged += (_, value) => SetEmission(value);
        SetEmission(rate.Value);
        updateLesson = elapsed => particles.Update((float)elapsed);
        Footer(area, "停止发射", () => particles.Stop(), "重新发射", () => particles.Reset(19));
    }

    private static void SetCanvas(UiPanelNode area, Action<DrawingContext, Rect> paint) =>
        area.Add(new LessonCanvas(paint) { Layout = UiLayoutSpec.Stretch(0, 0, 0, 56) });

    private sealed class LessonCanvas(Action<DrawingContext, Rect> paint) : UiNode
    {
        protected override void DrawSelf(DrawingContext graphics)
        {
            Rect bounds = GetAbsoluteBounds().ToRect();
            if (bounds.Width > 0 && bounds.Height > 0)
                paint(graphics, bounds);
        }
    }

    private static UiImageNode DisplayImage(UiPanelNode area, Image image) => area.Add(new UiImageNode
    {
        Image = image,
        Layout = UiLayoutSpec.Stretch(8, 8, 8, 54)
    });
}
