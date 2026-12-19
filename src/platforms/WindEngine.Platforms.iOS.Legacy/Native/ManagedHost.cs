using System.Runtime.CompilerServices;

namespace WindEngine.Platforms.iOS.Legacy;

// UIKit retains the view hierarchy. The application owns one managed host for
// the lifetime of UIApplicationMain. No GCHandle is stored in an Objective-C ivar.
internal static unsafe partial class ManagedHost
{
    [DllImport("__Internal")] private static extern int UIApplicationMain(int argc, nint argv, nint principal, nint type);
    [DllImport("__Internal")] internal static extern nint NSHomeDirectory();
    [DllImport("__Internal")] private static extern nint glGetString(uint name);
    [DllImport("__Internal")] private static extern void glGetIntegerv(uint name, out int result);
    [DllImport("__Internal")] private static extern void glFinish();
    [DllImport("__Internal")] private static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("__Internal")] private static extern void glClear(uint bits);

    internal static string Bundle => ObjC.Text(NSBundle.ResourcePath(NSBundle.MainBundle())) ?? AppContext.BaseDirectory;
    internal static int ExcludeBackup(string path) =>
        NSURL.SetResourceValue(NSURL.FileURLWithPath(ObjC.String(path)), NSNumber.NumberWithBool(1), Field("NSURLIsExcludedFromBackupKey"), 0);
    internal static int IsApplicationActive() => UIApplication.ApplicationState(UIApplication.SharedApplication()) == 0 ? 1 : 0;
    static LegacyIOSHost? host;
    internal static nint View { get; private set; }
    static nint appDelegate, window, context, gl, editor, link, errorLabel;
    static bool initialized;
    static readonly string RectEncoding = IntPtr.Size == 8 ? "{CGRect={CGPoint=dd}{CGSize=dd}}" : "{CGRect={CGPoint=ff}{CGSize=ff}}";
    static readonly string BoolEncoding = IntPtr.Size == 8 ? "B" : "c";

    static (string, nint, string) ActionMethod(string name, delegate* unmanaged<nint, nint, nint, void> action)
        => (name, (nint)action, "v@:@");
    static (string, nint, string) PairMethod(string name, delegate* unmanaged<nint, nint, nint, nint, void> action)
        => (name, (nint)action, "v@:@@");

    internal static int Run(LegacyIOSHost instance)
    {
        using var pool = new AutoreleasePool();
        RegisterViews();
        Register("WindLegacyApplication", "UIResponder", ["UIApplicationDelegate", "GLKViewDelegate", "UITextViewDelegate"],
            ("window", (nint)(delegate* unmanaged<nint, nint, nint>)&GetWindow, "@@:"),
            ActionMethod("setWindow:", &SetWindow),
            ("application:didFinishLaunchingWithOptions:", (nint)(delegate* unmanaged<nint, nint, nint, nint, byte>)&Launch, BoolEncoding + "@:@@"),
            ActionMethod("applicationWillResignActive:", &Resign), ActionMethod("applicationDidBecomeActive:", &Activate),
            PairMethod("application:didRegisterUserNotificationSettings:", &Registered),
            PairMethod("application:didReceiveLocalNotification:", &Received),
            ActionMethod("initializeGame:", &Initialize), ActionMethod("display:", &Display), ActionMethod("wake:", &Wake),
            ("glkView:drawInRect:", (nint)(delegate* unmanaged<nint, nint, nint, CGRect, void>)&Draw, "v@:@" + RectEncoding),
            ActionMethod("keyboardChanged:", &KeyboardChanged), ActionMethod("audioInterrupted:", &Interrupted),
            ActionMethod("textViewDidChange:", &TextChanged), ActionMethod("textViewDidChangeSelection:", &TextChanged),
            ("textView:shouldChangeTextInRange:replacementText:", (nint)(delegate* unmanaged<nint, nint, nint, NSRange, nint, byte>)&ShouldChange,
                BoolEncoding + "@:@" + (IntPtr.Size == 8 ? "{_NSRange=QQ}" : "{_NSRange=II}") + "@"));
        host = instance;
        try { return UIApplicationMain(0, 0, 0, ObjC.String("WindLegacyApplication")); }
        finally { host = null; }
    }

    [UnmanagedCallersOnly] static nint GetWindow(nint self, nint cmd) => window;
    [UnmanagedCallersOnly]
    static void SetWindow(nint self, nint cmd, nint value)
    {
        try { nint old = window; window = NSObject.Retain(value); NSObject.Release(old); }
        catch (Exception e) { Failure(e); }
    }
    static void Failure(Exception e)
    {
        try { ShowError(e.ToString()); }
        catch (Exception) { Console.Error.WriteLine(e); }
    }

    [UnmanagedCallersOnly]
    static byte Launch(nint self, nint cmd, nint app, nint options)
    {
        try
        {
            appDelegate = self;
            TakeNote(NSDictionary.ObjectForKey(options, Field("UIApplicationLaunchOptionsLocalNotificationKey")));
            var bounds = UIScreen.Bounds(UIScreen.MainScreen());
            View = NSObject.Autorelease(UIView.InitWithFrame(Alloc("WindGameView"), bounds));
            context = EAGLContext.InitWithAPI(Alloc("EAGLContext"), 2);
            if (context == 0 || EAGLContext.SetCurrentContext(context) == 0) return 0;
            gl = NSObject.Autorelease(GLKView.InitWithFrame(Alloc("GLKView"), UIView.Bounds(View), context));
            if (gl == 0) return 0;
            GLKView.SetDrawableColorFormat(gl, 0);
            string extensions = Marshal.PtrToStringUTF8(glGetString(0x1F03)) ?? "";
            GLKView.SetDrawableDepthFormat(gl, extensions.Split(' ').Contains("GL_OES_depth24") ? 2 : 1);
            GLKView.SetDrawableStencilFormat(gl, 0);
            GLKView.SetDrawableMultisample(gl, 0);
            GLKView.SetEnableSetNeedsDisplay(gl, 0);
            UIView.SetUserInteractionEnabled(gl, 0);
            UIView.SetAutoresizingMask(gl, 18);
            var scale = (NFloat)Math.Min((double)UIScreen.Scale(UIScreen.MainScreen()), 2.0);
            UIView.SetContentScaleFactor(gl, scale);
            GLKView.SetDelegate(gl, self);
            UIView.AddSubview(View, gl);
            UIView.SetMultipleTouchEnabled(View, 1);
            UIView.SetContentScaleFactor(View, scale);
            nint controller = NSObject.Autorelease(New("WindGameController"));
            UIViewController.SetView(controller, View);
            window = UIView.InitWithFrame(Alloc("UIWindow"), bounds);
            UIWindow.SetRootViewController(window, controller);
            UIWindow.MakeKeyAndVisible(window);
            UIResponder.BecomeFirstResponder(View);
            editor = NSObject.Autorelease(UIView.InitWithFrame(Alloc("WindEditor"), new(0, 0, 1, 1)));
            UIView.SetAlpha(editor, (NFloat)0.01);
            UITextView.SetDelegate(editor, self);
            UITextInputTraits.SetAutocorrectionType(editor, 1);
            UITextInputTraits.SetReturnKeyType(editor, 9);
            UIScrollView.SetScrollEnabled(editor, 0);
            UIView.AddSubview(View, editor);
            nint center = NSNotificationCenter.DefaultCenter();
            NSNotificationCenter.AddObserver(center, self, Selector("keyboardChanged:"), Field("UIKeyboardWillChangeFrameNotification"), 0);
            NSNotificationCenter.AddObserver(center, self, Selector("audioInterrupted:"), Field("AVAudioSessionInterruptionNotification"), 0);
            link = NSObject.Retain(CADisplayLink.DisplayLinkWithTarget(self, Selector("display:")));
            CADisplayLink.SetFrameInterval(link, 1);
            CADisplayLink.SetPaused(link, 1);
            CADisplayLink.AddToRunLoop(link, NSRunLoop.MainRunLoop(), Field("NSRunLoopCommonModes"));
            NSObject.PerformSelector(self, Selector("initializeGame:"), 0, 0.1);
            return 1;
        }
        catch (Exception e) { Failure(e); return 0; }
    }
    [UnmanagedCallersOnly]
    static void Initialize(nint self, nint cmd, nint arg)
    {
        try
        {
            EAGLContext.SetCurrentContext(context);
            GLKView.BindDrawable(gl);
            host?.Ready((int)GLKView.DrawableWidth(gl), (int)GLKView.DrawableHeight(gl));
            if (link == 0) return;
            initialized = true;
            CADisplayLink.SetPaused(link, 0);
        }
        catch (Exception e) { Failure(e); }
    }

    [UnmanagedCallersOnly]
    static void Display(nint self, nint cmd, nint sender)
    {
        try { GLKView.Display(gl); } catch (Exception e) { Failure(e); }
    }

    [UnmanagedCallersOnly]
    static void Draw(nint self, nint cmd, nint view, CGRect rect)
    {
        try
        {
            if (!initialized) { glClearColor(0, 0, 0, 1); glClear(0x4000); return; }
            glGetIntegerv(0x8CA6, out int framebuffer);
            host?.Frame(CADisplayLink.Timestamp(link), (int)GLKView.DrawableWidth(view), (int)GLKView.DrawableHeight(view), (uint)framebuffer);
        }
        catch (Exception e) { Failure(e); }
    }

    internal static void WakeMain()
    {
        using var pool = new AutoreleasePool();
        NSObject.PerformSelectorOnMainThread(appDelegate, Selector("wake:"), 0, 0);
    }
    [UnmanagedCallersOnly]
    static void Wake(nint self, nint cmd, nint arg)
    {
        try
        {
            if (!initialized) return;
            if (IsApplicationActive() != 0) EAGLContext.SetCurrentContext(context);
            host?.Pump();
        }
        catch (Exception e) { Failure(e); }
    }
    [UnmanagedCallersOnly]
    static void Activate(nint self, nint cmd, nint app)
    {
        try { if (initialized) { host?.Active(1); CADisplayLink.SetPaused(link, 0); } }
        catch (Exception e) { Failure(e); }
    }
    [UnmanagedCallersOnly]
    static void Resign(nint self, nint cmd, nint app)
    {
        try
        {
            CADisplayLink.SetPaused(link, 1);
            if (initialized) host?.Active(0);
            EAGLContext.SetCurrentContext(context);
            glFinish();
            UIResponder.ResignFirstResponder(editor);
        }
        catch (Exception e) { Failure(e); }
    }

    internal static void ShowError(string message)
    {
        Console.Error.WriteLine(message);
        OnMain(() =>
        {
            CADisplayLink.SetPaused(link, 1);
            if (View == 0) return;
            if (errorLabel == 0)
            {
                errorLabel = NSObject.Autorelease(UIView.InitWithFrame(Alloc("UILabel"), UIView.Bounds(View)));
                UIView.SetAutoresizingMask(errorLabel, 18);
                UILabel.SetNumberOfLines(errorLabel, 0);
                UILabel.SetFont(errorLabel, UIFont.SystemFontOfSize(13));
                UIView.SetBackgroundColor(errorLabel, UIColor.BlackColor());
                UILabel.SetTextColor(errorLabel, UIColor.WhiteColor());
                UIView.AddSubview(View, errorLabel);
            }
            UILabel.SetText(errorLabel, ObjC.String(message));
        });
    }
    internal static void OnMain(Action action)
    {
        var handle = GCHandle.Alloc(action);
        try { Post(GCHandle.ToIntPtr(handle), &Execute); }
        catch { handle.Free(); throw; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Execute(nint data)
    {
        var handle = GCHandle.FromIntPtr(data);
        try { ((Action)handle.Target!)(); }
        catch (Exception e) { Console.Error.WriteLine(e); }
        finally { handle.Free(); }
    }
    internal static void Stop()
    {
        initialized = false;
        Interlocked.Exchange(ref permission, null)?.TrySetCanceled();
        SetGravityActive(0);
        StopAudio();
        CADisplayLink.Invalidate(link);
        NSObject.Release(link);
        link = 0;
        UIView.SetUserInteractionEnabled(View, 0);
        UITextView.SetDelegate(editor, 0);
        GLKView.SetDelegate(gl, 0);
        NSNotificationCenter.RemoveObserver(NSNotificationCenter.DefaultCenter(), appDelegate);
        NSObject.Release(context);
        context = 0;
    }
}
