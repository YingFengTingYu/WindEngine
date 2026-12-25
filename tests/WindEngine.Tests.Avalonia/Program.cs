using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.OpenGL;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Hosts.Avalonia;
using WindEngine.Input;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;
using KeyboardOptions = Avalonia.Input.TextInput.TextInputOptions;
using Application = Avalonia.Application;
using Game = WindEngine.App.Application;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var builder = AppBuilder.Configure<ProbeApp>().UsePlatformDetect();
        if (OperatingSystem.IsLinux())
            builder.With(new X11PlatformOptions
            {
                RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software]
            });
        if (args.Contains("--wgl"))
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Wgl] });
        return builder.StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class ProbeApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new InvalidOperationException("Run with a desktop lifetime.");
        var left = new ProbeView(67);
        var right = new ProbeView(159);
        var parent = new Border { Child = left };
        Grid.SetColumn(right, 1);
        var window = new Window
        {
            Width = 540, Height = 260, ShowActivated = false, ShowInTaskbar = false, Opacity = 0,
            Content = new Grid { ColumnDefinitions = new("*,*"), Children = { parent, right } }
        };

        desktop.MainWindow = window;
        window.Opened += async (_, _) =>
        {
            try
            {
                await Verify(left, right, parent, window).WaitAsync(TimeSpan.FromSeconds(20));
                Console.WriteLine("PASS Avalonia GL pixels, input, services, resize, async work, pause, reattach, restart and independent views.");
                desktop.Shutdown();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                desktop.Shutdown(1);
            }
        };
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task Verify(ProbeView left, ProbeView right, Border parent, Window window)
    {
        static async Task Until(Func<bool> ready, string label)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (!ready())
            {
                if (timeout.IsCancellationRequested) throw new TimeoutException(label);
                await Task.Delay(15);
            }
        }

        await Until(() => left.Frames > 3 && right.Frames > 3, "OpenGlControlBase didn't provide both surfaces.");
        var first = left.Current!;
        var other = right.Current!;
        if (first.Loop == other.Loop) throw new Exception("Shared game loop.");
        long revision = first.Presentation.Request(new(RenderRate.Cap(30), PresentMode.Immediate));
        await Until(() => first.Presentation.Status.ProcessedRevision == revision, "Presentation request stalled.");
        if (first.Presentation.Status is not { State: PresentationState.Constrained, RateLimit: 30,
            Native.Control: PresentationControl.SystemManaged } || other.Presentation.Status.Revision != 0)
            throw new Exception("An embedded view claimed native synchronization or shared its pacing policy.");
        string? language = Application.Current?.PlatformSettings?.PreferredApplicationLanguage;
        if (first.GetSystemLanguage() != (string.IsNullOrWhiteSpace(language) ? "und" : language.Trim().Replace('_', '-')))
            throw new Exception("UI language.");
        first.Storage!.UserData.Write("session.dat", [17]);
        if (other.Storage!.UserData.Read("session.dat") != null) throw new Exception("Shared user data.");
        if (first.Text is not IAsyncClipboardHandler or not IAsyncClipboardReader)
            throw new Exception("Missing async clipboard bridge.");
        if (first.Notifications.Delivery != NotificationDelivery.WhileRunning ||
            !await first.Notifications.RequestPermissionAsync() ||
            !await first.Notifications.ReplaceAsync([new("test", DateTimeOffset.UtcNow.AddMinutes(1), "Title", "Body")]) ||
            !await first.Notifications.ReplaceAsync([]))
            throw new Exception("In-app reminders.");
        int Cards() => window.GetVisualDescendants().OfType<NotificationCard>().Count();
        await first.Interaction.ShowExceptionAsync("Preview", new Exception("Test message"));
        await Until(() => Cards() == 1, "No error notification.");
        await other.Notifications.ReplaceAsync([new("test", DateTimeOffset.UtcNow.AddMilliseconds(100), "Title", "Body")]);
        await Until(() => Cards() == 2, "No scheduled notification.");
        window.GetVisualDescendants().OfType<WindowNotificationManager>().Single().CloseAll();
        var center = new Point(left.Bounds.Width / 2, left.Bounds.Height / 2);
        if (left.InputHitTest(center) != left) throw new Exception("The viewport does not receive pointer hits.");
        using var pointer = new Pointer(7, PointerType.Mouse, true);
        left.RaiseEvent(new PointerPressedEventArgs(left, pointer, left, center, 1,
            new(default, PointerUpdateKind.LeftButtonPressed), default));
        if (pointer.Captured != left) throw new Exception("Pointer capture failed.");
        left.RaiseEvent(new PointerReleasedEventArgs(left, pointer, left, center, 2,
            new(default, PointerUpdateKind.LeftButtonReleased), default, MouseButton.Left));
        if (pointer.Captured != null) throw new Exception("Pointer capture leaked.");
        left.RaiseEvent(new PointerWheelEventArgs(left, pointer, left, center, 3,
            new(default, PointerUpdateKind.Other), default, new(0, 1)));
        await Until(() => first.Input.Mouse.ScrollWheelValue == 120, "Wheel input.");
        if (first.Click == null || Math.Abs(first.Click.Value.X - 480) > 3 ||
            Math.Abs(first.Click.Value.Y - 270) > 3 || other.Click != null)
            throw new Exception($"Incorrect pointer mapping: {first.Click}.");
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A });
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.A });
        await Until(() => first.Keys.Count >= 2, "Missing keyboard edges.");
        if (!first.Keys.SequenceEqual([true, false]) || other.Keys.Count != 0) throw new Exception("Key isolation.");

        using var touch = new Pointer(8, PointerType.Touch, true);
        left.RaiseEvent(new PointerPressedEventArgs(left, touch, left, center, 4,
            new(default, PointerUpdateKind.LeftButtonPressed), default));
        await Until(() => first.Input.Touches.Count == 1, "Touch press.");
        touch.Capture(null);
        await Until(() => first.Input.Touches.Count == 0, "Touch cancellation.");

        var edits = new List<string>();
        UiTextInputNode field = null!;
        UiRootHandle editor = null!;
        await left.InvokeAsync(_ =>
        {
            first.Text.TextComposition += (_, e) => edits.Add(e.Text);
            first.Text.TextInput += (_, e) => edits.Add(e.Text);
            var panel = new UiPanelNode { Layout = UiLayoutSpec.Fill() };
            field = panel.Add(new UiTextInputNode
            {
                Layout = UiLayoutSpec.Absolute(20, 20, 240, 48), Font = first.Fonts.Create(18),
                Text = "A🏁B", ReturnKeyType = TextReturnKeyType.Search, KeyboardType = TextKeyboardType.Email
            });
            editor = first.UI.AddRoot(panel);
            editor.SetFocused();
            editor.InputRouter.SetFocus(field);
            field.SetSelection(3, 1);
        });
        var request = new TextInputMethodClientRequestedEventArgs
            { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        left.RaiseEvent(request);
        if (request.Client == null) throw new Exception("No input method client.");
        if (!request.Client.SupportsSurroundingText || request.Client.SurroundingText != "A🏁B" ||
            request.Client.Selection != new TextSelection(3, 1) ||
            KeyboardOptions.GetContentType(left) != TextInputContentType.Email ||
            KeyboardOptions.GetReturnKeyType(left) != TextInputReturnKeyType.Search)
            throw new Exception($"Text context {request.Client.SurroundingText} {request.Client.Selection}.");
        request.Client.Selection = new TextSelection(2, 3);
        await Until(() => field.SelectionStart == 1 && field.CursorIndex == 3, "UTF-16 selection normalization.");
        request.Client.SetPreeditText("feng", 4);
        await Until(() => field.IsComposing, "Preedit never reached the WindEngine editor.");
        left.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "风" });
        await Until(() => edits.Count >= 2, "Text composition.");
        if (!edits.SequenceEqual(["feng", "风"]) || field.IsComposing || field.Text != "A风B" ||
            request.Client.SurroundingText != field.Text || request.Client.Selection != new TextSelection(2, 2))
            throw new Exception($"Incorrect text commit {field.Text}, {request.Client.Selection}.");
        request.Client.ExecuteContextMenuAction(ContextMenuAction.SelectAll);
        await Until(() => request.Client.Selection == new TextSelection(0, 3), "Select all.");
        await left.InvokeAsync(_ => field.PasswordChar = '*');
        if (request.Client.SupportsSurroundingText || request.Client.SurroundingText.Length != 0 ||
            request.Client.Selection != default || !KeyboardOptions.GetIsSensitive(left))
            throw new Exception("Password context leaked.");
        await left.InvokeAsync(_ =>
        {
            field.PasswordChar = '\0';
            field.MaxLength = 4;
            field.SetCursorIndex(field.Text.Length);
        });
        left.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "中文" });
        await Until(() => field.Text == "A风B中", "Engine max length.");
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back });
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Back });
        await Until(() => request.Client.SurroundingText == "A风B", "Backspace and surrounding text.");
        await left.InvokeAsync(_ =>
        {
            field.Multiline = true;
            field.MaxLength = 48;
            field.ReturnKeyType = TextReturnKeyType.Return;
        });
        if (!KeyboardOptions.GetMultiline(left) || KeyboardOptions.GetIsSensitive(left) ||
            KeyboardOptions.GetReturnKeyType(left) != TextInputReturnKeyType.Return)
            throw new Exception("Stale keyboard options.");
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        left.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter });
        await Until(() => field.Text == "A风B\n", "Multiline Enter.");
        await left.InvokeAsync(game =>
        {
            editor.Dispose();
            field.Font?.Dispose();
            if (first.Text.Enabled) throw new Exception("Stale text session.");
            game.Render.FrameResolution = FrameRenderResolution.AtScale(0.5);
        });

        int oldWidth = first.Viewport.PixelWidth;
        window.Width += 100;
        await Until(() => first.Viewport.PixelWidth > oldWidth, "No physical resize.");
        left.LogicalWidth = 1024;
        left.LogicalHeight = 512;
        await Until(() => first.Viewport.LogicalBounds.Width >= 1024, "No logical resize.");

        left.Pause();
        await Until(() => !first.IsActive, "No pause.");
        int frozen = first.Updates;
        int active = other.Updates;
        oldWidth = first.Viewport.PixelWidth;
        window.Width += 60;
        await Until(() => first.Viewport.PixelWidth > oldWidth, "Paused resize.");
        await Task.Run(async () => await first.Loop.InvokeAsync(() =>
        {
            if (Game.Current != first) throw new Exception("Incorrect loop.");
            using var image = first.Render.GraphicsDriver.CreateImage(1, 1);
            first.Render.GraphicsDriver.SetImageData(image, [-1]);
        }));
        await Until(() => other.Updates > active, "Second view stopped.");
        if (first.Updates != frozen) throw new Exception("Paused game still updating.");
        left.Resume();
        await Until(() => first.Updates > frozen, "No resume.");

        parent.IsVisible = false;
        await Until(() => !first.IsActive, "Hidden parent.");
        parent.IsVisible = true;
        await Until(() => first.IsActive, "Visible parent.");
        parent.Child = null;
        if (!first.IsDisposed || other.IsDisposed) throw new Exception("Unexpected lifetime after detaching.");
        parent.Child = left;
        await Until(() => left.IsRunning && left.Current != first, "No new game on reattachment.");
        if (left.Current!.Storage!.UserData.Read("session.dat") is not [17]) throw new Exception("Lost session data.");
        await left.InvokeAsync(game => game.RequestExit());
        await Until(() => !left.IsRunning, "Game did not exit.");
        if (!window.IsVisible || !right.IsRunning) throw new Exception("Exit affected parent or sibling.");

        left.Restart();
        await Until(() => left.IsRunning, "Failed to restart.");
        left.Stop();
        await Until(() => !left.IsRunning && left.Current!.IsDisposed, "Stop didn't dispose.");
    }
}

internal sealed class ProbeView : WindEngineView
{
    private readonly byte red;
    public int Frames { get; private set; }
    public ProbeGame? Current { get; private set; }

    public ProbeView(byte red)
    {
        this.red = red;
        Restart();
    }

    public void Restart() => Start(services => Current = new ProbeGame(services, red));

    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        base.OnOpenGlRender(gl, fb);
        if (!IsRunning || Current is not { } game || !IsEffectivelyVisible) return;
        if (Frames == 0) Console.WriteLine($"GL {GlVersion.Type} {GlVersion.Major}.{GlVersion.Minor}, FBO {fb}");
        if (game.Viewport.PixelWidth != Math.Max(1, (int)(Bounds.Width * TopLevel.GetTopLevel(this)!.RenderScaling)))
            throw new Exception("Wrong framebuffer width.");
        var pixel = stackalloc byte[4];
        gl.ReadPixels(game.Viewport.PixelWidth / 2, game.Viewport.PixelHeight / 2, 1, 1,
            GlConsts.GL_RGBA, GlConsts.GL_UNSIGNED_BYTE, (nint)pixel);
        int error = gl.GetError();
        if (error != 0 || pixel[0] != red || pixel[1] != 133 || pixel[2] != 211 || pixel[3] != 255)
            throw new Exception($"GL error {error:X}, unexpected RGBA {pixel[0]}, {pixel[1]}, {pixel[2]}, {pixel[3]}. " +
                $"Expected red {red}, frame {Frames}, size {game.Viewport.PixelWidth}x{game.Viewport.PixelHeight}, " +
                $"active {game.IsActive}, frame size {game.Render.FrameRenderSize}.");
        Frames++;
    }
}

internal sealed class ProbeGame(AppHostServices services, byte red) : Game(services)
{
    public ITextInputHandler Text { get; } = services.TextInput!;
    public int Updates { get; private set; }
    public List<bool> Keys { get; } = [];
    public System.Numerics.Vector2? Click { get; private set; }

    protected override void OnInitialize() => Input.EventReceived += e =>
    {
        if (e.Kind == InputEventKind.Keyboard) Keys.Add(!Input.Keyboard.IsKeyUp((KeyCode)'A'));
        if (e.Kind == InputEventKind.Mouse && e.MouseState.LeftButton == InputButtonState.Pressed)
            Click = e.LogicalPosition;
    };

    protected override void OnUpdate(TimeSpan elapsed) => Updates++;

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        graphics.Color = new Color(red, 133, 211);
        graphics.FillRect(Viewport.EnclosingLogicalBounds);
    }
}
