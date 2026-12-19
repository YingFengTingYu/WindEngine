using CoreAnimation;
using CoreGraphics;
using Foundation;
using Metal;
using MetalKit;
using UIKit;
using WindEngine.Platforms.visionOS.Audio;
using WindEngine.Platforms.visionOS.Input;

namespace WindEngine.Platforms.visionOS;

[Register("WindAppDelegate")]
public sealed class WindAppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        VisionOSHost.Current!.Notifications.Attach();
        return true;
    }
}

[Register("WindScene")]
public sealed class WindScene : UIWindowSceneDelegate
{
    private VisionOSHost? host;
    private WindView? view;
    private WindFrameDelegate? frames;
    private TextEditor? editor;
    private AudioSession? session;
    private IMTLDevice? device;
    private bool initialized;
    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession sceneSession, UISceneConnectionOptions options)
    {
        var owner = VisionOSHost.Current!;
        try
        {
            owner.Connect(this);
            host = owner;
            owner.Notifications.Activate(options.NotificationResponse);
            Window = new UIWindow((UIWindowScene)scene);
            device = MTLDevice.SystemDefault ?? throw new NotSupportedException("Metal unavailable.");
            frames = new WindFrameDelegate(this);
            view = new WindView(Window.Bounds, device, owner)
            {
                ColorPixelFormat = MTLPixelFormat.BGRA8Unorm,
                AutoResizeDrawable = true,
                Paused = true,
                PreferredFramesPerSecond = owner.FrameRate,
                MultipleTouchEnabled = true,
                Delegate = frames
            };
            editor = new TextEditor(owner, view);
            owner.Editor.Attach(editor);
            session = new AudioSession();
            Window.RootViewController = new UIViewController { View = view };
            Window.MakeKeyAndVisible();
            view.BecomeFirstResponder();
        }
        catch (Exception error)
        {
            owner.Fail(error);
            Close();
            Destroy(scene);
        }
    }

    private void Destroy(UIScene scene)
    {
        // UIKit rejects session destruction for a single-scene manifest. Detach
        // the window after the frame callback returns so the drawable stays valid.
        var app = UIApplication.SharedApplication;
        if (app.SupportsMultipleScenes)
            app.RequestSceneSessionDestruction(scene.Session, null, error =>
            {
                Console.Error.WriteLine(error.LocalizedDescription);
                Close();
            });
        else
            NSOperationQueue.MainQueue.AddOperation(Close);
    }

    internal void Draw(MTKView sender)
    {
        if (host == null || sender != view || sender.Paused) return;
        var bounds = sender.Bounds;
        var size = sender.DrawableSize;
        if (bounds.Width <= 0 || bounds.Height <= 0 || size.Width < 1 || size.Height < 1) return;
        var safe = sender.SafeAreaInsets;
        float sx = (float)(size.Width / bounds.Width), sy = (float)(size.Height / bounds.Height);
        if (session?.CallbackError is { } audioError) host.Fail(audioError);
        if (!host.Frame(sender, new(CAAnimation.CurrentMediaTime(), (int)size.Width, (int)size.Height,
            new((float)safe.Left * sx, (float)safe.Top * sy, (float)safe.Right * sx, (float)safe.Bottom * sy))))
        {
            sender.Paused = true;
            session?.SetActive(null);
            if (Window?.WindowScene is { } scene) Destroy(scene);
            return;
        }
        if (initialized) return;
        initialized = true;
        Console.WriteLine($"WindEngine visionOS first frame {(int)size.Width}x{(int)size.Height}");
        session?.SetActive(host.Audio);
    }

    public override void DidBecomeActive(UIScene scene)
    {
        if (view == null || host == null) return;
        view.Paused = false;
        if (!initialized) return;
        host.Active(true);
        session?.SetActive(host.Audio);
    }

    public override void WillResignActive(UIScene scene)
    {
        if (view != null) view.Paused = true;
        session?.SetActive(null);
        if (initialized) host?.Active(false);
    }

    public override void DidEnterBackground(UIScene scene)
    {
        if (host?.Diagnostics == true) Console.WriteLine("[Scene] entered background");
    }

    public override void WillEnterForeground(UIScene scene)
    {
        if (host?.Diagnostics == true) Console.WriteLine("[Scene] entering foreground");
    }

    public override void DidDisconnect(UIScene scene) => Close();

    internal void Close()
    {
        if (host == null) return;
        var owner = host;
        host = null;
        if (view != null)
        {
            view.Paused = true;
            view.Delegate = null;
        }
        initialized = false;
        DisposalBatch cleanup = new();
        cleanup.Dispose(session);
        cleanup.Run(owner.CloseScene);
        owner.Editor.Attach(null);
        cleanup.Dispose(editor);
        cleanup.Dispose(frames);
        if (Window != null)
        {
            Window.Hidden = true;
            Window.RootViewController = null;
            Window.WindowScene = null;
        }
        cleanup.Dispose(view);
        cleanup.Dispose(device);
        cleanup.Dispose(Window);
        Window = null;
        view = null;
        device = null;
        editor = null;
        session = null;
        frames = null;
        try { cleanup.ThrowIfFailed("visionOS scene disconnect failed."); }
        catch (Exception error) { owner.Fail(error); }
    }
}

[Register("WindFrameDelegate")]
public sealed class WindFrameDelegate : MTKViewDelegate
{
    private readonly WindScene scene;
    internal WindFrameDelegate(WindScene scene) => this.scene = scene;
    public override void Draw(MTKView view) => scene.Draw(view);
    // The frame samples the new drawable size and safe area together.
    public override void DrawableSizeWillChange(MTKView view, CGSize size) { }
}

[Register("WindView")]
public sealed class WindView : MTKView
{
    private readonly VisionOSHost host;
    internal WindView(CGRect bounds, IMTLDevice device, VisionOSHost host) : base(bounds, device) => this.host = host;
    public override bool CanBecomeFirstResponder => true;
    public override void TouchesBegan(NSSet touches, UIEvent? evt) => Send(touches, 0);
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => Send(touches, 1);
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Send(touches, 2);
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Send(touches, 3);

    private void Send(NSSet touches, int phase)
    {
        var bounds = Bounds;
        if (Paused || bounds.Width <= 0 || bounds.Height <= 0) return;
        var size = DrawableSize;
        foreach (UITouch touch in touches.AllObjects())
        {
            var point = touch.LocationInView(this);
            host.Touch(phase, (nuint)(nint)touch.Handle, (float)(point.X * size.Width / bounds.Width),
                (float)(point.Y * size.Height / bounds.Height));
        }
    }
}
