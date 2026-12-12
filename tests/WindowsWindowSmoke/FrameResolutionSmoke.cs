using WindEngine.Animation.Spine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Fonts;
using WindEngine.Resources;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

internal sealed partial class MouseSmoke
{
    private enum Stage { WindowNative, WindowScaled, WindowResized, FullscreenCapped, FullscreenInput, FullscreenNative, Restored }

    private static readonly Color SceneColor = new(224, 44, 21);
    private static readonly Color UiColor = new(21, 194, 57);
    private static readonly Color OffscreenColor = new(39, 66, 228);
    private readonly FrameRenderResolution windowScale = FrameRenderResolution.AtScale(0.75);
    private readonly FrameRenderResolution fullscreenLimit = FrameRenderResolution.FitWithin(960, 540);
    private DeviceImage offscreen;
    private DeviceImage blackTexture;
    private ResourceLease<RenderEffectDefinition> effectResource;
    private RenderEffect sceneEffect;
    private Font font;
    private UiTextInputNode field;
    private Stage stage;
    private int framesInStage;
    private bool nativeCompositionChecked;
    private (int Width, int Height) resizedWindow;

    protected override void OnInitialize()
    {
        RunWhenInactive = true;
        VerifyTransfers(Render.GraphicsDriver);
        font = Fonts.Create(16);
        SpineModule.Register(this);
        effectResource = new SpineResources(Resources).TwoColor.Load();
        sceneEffect = Render.RenderDevice.GetEffect(effectResource.Value);
        sceneEffect.SetColor("DarkColor", SceneColor);
        blackTexture = Render.GraphicsDriver.CreateImage(1, 1);
        Render.GraphicsDriver.SetImageData(blackTexture, [unchecked((int)0xFF000000)]);
        offscreen = Render.CreateSceneRenderTarget(48, 48, enableMsaa: true);
        var root = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
        root.Add(new UiPanelNode { Layout = UiLayoutSpec.Absolute(210, 130, 48, 50), FillColor = UiColor });
        field = root.Add(new UiTextInputNode
        {
            Font = font,
            Layout = UiLayoutSpec.Absolute(40, 130, 144, 40),
            Text = "WindEngine",
            Padding = new(4)
        });
        var ui = new UiRoot(root) { DrawWithManager = true, UpdateWithManager = true, AutoUpdateViewportFromScreen = false };
        UI.AddRoot(ui);
        ui.UpdateViewport(host.Options.Width, host.Options.Height);
    }

    private static void VerifyTransfers(IGraphicsDriver driver)
    {
        using var page = driver.CreateImage(7, 5);
        var pixels = Enumerable.Range(0, 35).Select(i => unchecked((int)0xff113300) + i).ToArray();
        driver.SetImageData(page, pixels);
        using var outer = driver.CreateImage(page, 1, 1, 5, 4);
        using var inner = driver.CreateImage(outer, 2, 1, 2, 2);
        int[] region = new int[3];
        driver.GetImageData(inner, region);
        Check(region.AsSpan().SequenceEqual(new[] { pixels[17], pixels[18], pixels[24] }));
        using var copy = driver.CreateImageCopy(inner);
        driver.SetImageData(inner, new Rect(1, 0, 1, 2), new byte[] { 11, 22, 33, 255, 44, 55, 66, 255 });
        int[] original = new int[4];
        driver.GetImageData(copy, original);
        Check(original.AsSpan().SequenceEqual(new[] { pixels[17], pixels[18], pixels[24], pixels[25] }));
        pixels[18] = unchecked((int)0xff21160b);
        pixels[25] = unchecked((int)0xff42372c);
        int[] actual = new int[35];
        driver.GetImageData(page, actual);
        Check(actual.AsSpan().SequenceEqual(pixels));
        Console.WriteLine("PASS nested device transfers, cropped copy and partial update");
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        var target = Render.CreateGraphics(offscreen);
        try { target.Clear(OffscreenColor); }
        finally { target.PrepareForReuse(); }

        graphics.Clear(Color.Black);
        using (var pass = new RenderEffectAutoState(graphics, sceneEffect))
        {
            Check(!pass.IsDone);
            graphics.DrawImage(blackTexture, new Rect(40, 30, 48, 48), new Rect(0, 0, 1, 1));
        }
        graphics.DrawImage(offscreen, 40, 80);
        graphics.SetColor(Color.White);
        graphics.SetFont(font);
        graphics.DrawString($"Output {Render.ScreenWidth}x{Render.ScreenHeight}  Frame {Render.FrameRenderSize}", 15, 220);
        if (!captureChecked || stage > Stage.Restored || ++framesInStage < 3) return;

        framesInStage = 0;
        Stage step = stage++;
        var output = (host.ClientWidth, host.ClientHeight);
        FrameRenderResolution policy = step switch
        {
            Stage.WindowScaled or Stage.WindowResized => windowScale,
            Stage.FullscreenCapped or Stage.FullscreenInput => fullscreenLimit,
            _ => FrameRenderResolution.Native
        };
        var size = policy.GetSize(output.ClientWidth, output.ClientHeight);
        Check(host.IsFullScreen == (step is Stage.FullscreenCapped or Stage.FullscreenInput or Stage.FullscreenNative));
        Check(Render.FrameRenderSize == size);
        var current = Render.RenderDevice.CurrentTargets;
        Check(current.IsScreen == (size == output));
        if (step is Stage.FullscreenCapped or Stage.FullscreenInput) Check(current.Image is DeviceImage { RequestedSampleCount: 4 });
        if (step is Stage.WindowResized or Stage.Restored) Check(output == resizedWindow);
        int samples = (current.Image as DeviceImage)?.ActualSampleCount ?? 1;
        Console.WriteLine($"{(host.IsFullScreen ? "Fullscreen" : "Windowed")} output {output}, frame {size}, {samples}x samples.");
        Loop.Post(() => Advance(step));
    }

    private void Advance(Stage step)
    {
        if (checkPresentedPixels)
        {
            DwmFlush();
            CheckPixel(62, 51, SceneColor);
            CheckPixel(62, 102, OffscreenColor);
            CheckPixel(230, 155, UiColor);
        }

        switch (step)
        {
            case Stage.WindowNative:
                Render.FrameResolution = windowScale;
                ClickField();
                break;
            case Stage.WindowScaled:
                CheckNativeFocus();
                SendMessageW(host.WindowHandle, 0x0102, '!', 0); // WM_CHAR
                Check(field.Text.Contains('!'));
                resizedWindow = (host.ClientWidth - 37, host.ClientHeight - 25);
                host.SetPreferredWindowSize(resizedWindow.Width, resizedWindow.Height);
                break;
            case Stage.WindowResized:
                CheckNativeFocus();
                Render.FrameMultisampling = true;
                Render.FrameResolution = fullscreenLimit;
                host.ToggleFullScreen();
                break;
            case Stage.FullscreenCapped:
                ClickField();
                break;
            case Stage.FullscreenInput:
                CheckNativeFocus();
                Render.FrameResolution = FrameRenderResolution.Native;
                break;
            case Stage.FullscreenNative:
                host.ToggleFullScreen();
                break;
            case Stage.Restored:
                CheckMaximizedRestore();
                Console.WriteLine("Win32 mouse hit and native text input passed in the resolution smoke test.");
                Console.WriteLine(nativeCompositionChecked ? "Native IME composition position verified." : "The active input method exposes no composition position.");
                host.RequestExit();
                break;
        }
    }

    private void CheckMaximizedRestore()
    {
        nint window = host.WindowHandle;
        Check(GetWindowRect(window, out var normal));
        ShowWindow(window, 3); // SW_MAXIMIZE
        Check(IsZoomed(window) && GetWindowRect(window, out _));
        host.SetFullScreen(true);
        host.SetFullScreen(false);
        Check(IsZoomed(window));
        ShowWindow(window, 9); // SW_RESTORE
        Check(GetWindowRect(window, out var restored) && restored == normal);
        Console.WriteLine("Maximized window and its normal restore bounds preserved.");
    }

    private void ClickField()
    {
        Rect pixel = Viewport.Transform.LogicalToPixelBounds(new Rect(110, 147, 1, 1));
        nint position = (pixel.Y << 16) | pixel.X;
        SendMessageW(host.WindowHandle, 0x0201, 1, position);
        SendMessageW(host.WindowHandle, 0x0202, 0, position);
    }

    private void CheckNativeFocus()
    {
        Check(field.IsFocused && textInput.Enabled);
        nint context = ImmGetContext(host.WindowHandle);
        if (context == 0) return;
        try
        {
            if (!ImmGetCompositionWindow(context, out var form) || form.Style != 2) return; // CFS_POINT
            var rect = Viewport.Transform.LogicalToPixelBounds(new Rect(40, 130, 144, 40));
            Check(form.Position.X >= rect.X && form.Position.X <= rect.X + rect.Width &&
                form.Position.Y >= rect.Y && form.Position.Y <= rect.Y + rect.Height);
            nativeCompositionChecked = true;
        }
        finally { ImmReleaseContext(host.WindowHandle, context); }
    }

    private void CheckPixel(int logicalX, int logicalY, Color color)
    {
        Rect pixel = Viewport.Transform.LogicalToPixelBounds(new Rect(logicalX, logicalY, 1, 1));
        var point = new NativePoint(pixel.X, pixel.Y);
        Check(ClientToScreen(host.WindowHandle, ref point));
        nint screen = GetDC(0);
        Check(screen != 0);
        try
        {
            uint value = GetPixel(screen, point.X, point.Y);
            int red = (int)(value & 255), green = (int)((value >> 8) & 255), blue = (int)((value >> 16) & 255);
            // Desktop capture can apply the display color profile. Check the dominant channel.
            bool matches = color.Red > 150 ? red > Math.Max(green, blue) + 75 :
                color.Green > 150 ? green > Math.Max(red, blue) + 75 :
                blue > Math.Max(red, green) + 75;
            if (value == uint.MaxValue || !matches)
                throw new InvalidOperationException($"Unexpected presented RGB ({red}, {green}, {blue}) at {point}, expected ({color.Red}, {color.Green}, {color.Blue}).");
        }
        finally { ReleaseDC(0, screen); }
    }

    protected override void OnDispose()
    {
        offscreen?.Dispose();
        blackTexture?.Dispose();
        effectResource?.Dispose();
        font?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativePoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionForm
    {
        public uint Style;
        public NativePoint Position;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("imm32.dll")]
    private static extern nint ImmGetContext(nint window);
    [DllImport("imm32.dll")]
    private static extern bool ImmGetCompositionWindow(nint context, out CompositionForm form);
    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(nint window, nint context);
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref NativePoint point);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out NativeRect bounds);
    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(nint dc, int x, int y);
}
