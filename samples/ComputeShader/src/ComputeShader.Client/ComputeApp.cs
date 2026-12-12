using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine.Fonts;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Layout;

namespace WindEngine.Samples.ComputeShader;

public sealed class ComputeApp(AppHostServices host, int frameLimit = 0) : Application(host)
{
    public const string Title = "WindEngine Compute Contours";
    private const int ImageWidth = 640;
    private const int ImageHeight = 360;
    private static readonly Color background = new(12, 19, 32);
    private static readonly Color ink = new(232, 246, 246);
    private static readonly Color muted = new(160, 187, 199);
    private static readonly Color accent = new(100, 226, 200);

    private ComputeDevice compute;
    private ComputePipeline pipeline;
    private ComputeBuffer parameters;
    private DeviceImage image;
    private ComputeBindings bindings;
    private uint groupsX;
    private uint groupsY;
    private float time;
    private int frames;
    private bool paused;
    private bool hasOutput;

    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters
    {
        public uint Width;
        public uint Height;
        public float Time;
        public float Padding;
    }

    protected override void OnInitialize()
    {
        RunWhenInactive = frameLimit > 0;
        compute = Render.ComputeDevice;
        string backend = Render.GraphicsDriver.RenderDevice.RenderEffectBackend;
        if (compute?.SupportsStorageImages != true)
        {
            string reason = $"{backend} does not expose compute with RGBA8 storage images on this device.";
            if (frameLimit > 0)
                throw new NotSupportedException(reason);

            BuildView(backend, reason);
            return;
        }

        using var shader = typeof(ComputeApp).Assembly.GetManifestResourceStream("Contours.windfx")
            ?? throw new InvalidOperationException("Missing embedded Contours.windfx.");
        using var bytes = new MemoryStream();
        shader.CopyTo(bytes);
        pipeline = compute.CreatePipeline(WindFxDocument.Read(bytes.ToArray()), "Contours");
        parameters = compute.CreateBuffer(ComputeBufferKind.Constant, Marshal.SizeOf<Parameters>());
        image = compute.CreateStorageImage(ImageWidth, ImageHeight);
        bindings = compute.CreateBindings(pipeline, new("parameters", parameters), new("outputImage", image));

        ComputeGroupSize threads = pipeline.WorkgroupSize;
        groupsX = (ImageWidth + threads.X - 1) / threads.X;
        groupsY = (ImageHeight + threads.Y - 1) / threads.Y;
        BuildView(backend, $"{ImageWidth} × {ImageHeight} RGBA8  ·  {groupsX} × {groupsY} workgroups  ·  {threads.X} × {threads.Y} threads per group");
    }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        if (!paused)
            time += (float)elapsed.TotalSeconds;
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(background);
        if (bindings == null)
            return;

        if (!paused || !hasOutput)
        {
            Parameters values = new() { Width = ImageWidth, Height = ImageHeight, Time = time };
            compute.WriteBuffer(parameters, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref values, 1)));
            compute.Dispatch(bindings, groupsX, groupsY);
            hasOutput = true;
        }

        // Application draws the UI after OnDraw. Its image node samples this frame's GPU output.
        if (frameLimit > 0 && ++frames == frameLimit)
        {
            Console.WriteLine($"PASS {Render.GraphicsDriver.RenderDevice.RenderEffectBackend}: {frames} compute frames.");
            RequestExit();
        }
    }

    protected override void OnDispose()
    {
        UI.ScreenRoot.RootNode.ClearChildren();
        bindings?.Dispose();
        image?.Dispose();
        parameters?.Dispose();
        pipeline?.Dispose();
    }

    private void BuildView(string backend, string detail)
    {
        var safeArea = UI.ScreenRoot.RootNode.Add(new UiSafeAreaNode());
        var panel = safeArea.Add(new UiPanelNode { Layout = UiLayoutSpec.Stretch(24, 12, 24, 12) });
        Font body = Fonts.Create(15);
        panel.Add(new UiLabelNode
        {
            Text = "Compute contours",
            Font = Fonts.Create(27),
            TextColor = ink,
            Layout = UiLayoutSpec.Top(0, 0, 124, 38)
        });
        panel.Add(new UiLabelNode
        {
            Text = backend,
            Font = body,
            TextColor = accent,
            Layout = UiLayoutSpec.Top(0, 39, 124, 23)
        });
        var preview = panel.Add(new UiPanelNode
        {
            Layout = UiLayoutSpec.Stretch(0, 72, 0, 48),
            FillColor = new(7, 13, 25),
            BorderColor = new(43, 70, 82),
            DrawBorder = true
        });
        if (image != null)
        {
            preview.Add(new UiImageNode { Image = image, Layout = UiLayoutSpec.Stretch(1, 1, 1, 1) });
            var pauseButton = panel.Add(new UiButtonNode
            {
                Text = "Pause",
                Font = body,
                NormalColor = new(25, 59, 65),
                HoverColor = new(32, 79, 83),
                PressedColor = new(17, 44, 51),
                FocusColor = accent,
                TextColor = ink,
                Layout = UiLayoutSpec.TopRight(0, 10, 112, 44)
            });
            pauseButton.Activated = _ =>
            {
                paused = !paused;
                pauseButton.Text = paused ? "Resume" : "Pause";
            };
        }

        var description = image == null ? preview : panel;
        description.Add(new UiLabelNode
        {
            Text = detail,
            Font = body,
            TextColor = image == null ? ink : muted,
            Wrapping = UiTextWrapping.Wrap,
            Layout = image == null ? UiLayoutSpec.Stretch(16, 12, 16, 12) : UiLayoutSpec.Bottom(0, 0, 0, 44)
        });
    }
}
