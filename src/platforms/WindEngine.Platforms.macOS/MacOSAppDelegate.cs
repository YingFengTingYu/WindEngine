using WindEngine.Audio.Decoding;
namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using CoreGraphics;
    using Foundation;
    using ObjCRuntime;
    using WindEngine;

    public abstract class MacOSAppDelegate : NSApplicationDelegate
    {
        private NSWindow? window;
        private MacOSHost? app;
        protected abstract App CreateApp(AppHostServices services);
        protected virtual MacOSHostOptions HostOptions => new();

        protected virtual MacOSGraphicsDrivers CreateGraphicsDrivers() => MacOSGraphicsDrivers.CreateDefault();
        protected virtual IRegistry CreateRegistry() => null;
        protected virtual MusicDecoderRegistry CreateMusicDecoders() => MusicDecoderRegistry.CreateDefault();
        public override void DidFinishLaunching(NSNotification notification)
        {
            MacOSHostOptions options = HostOptions;
            ConfigureApplicationMenu(options);
            CGRect frame = new(0, 0, options.Width, options.Height);
            MacOSInputSource inputSource = new();
            window = new MacOSGameWindow(frame) { Title = options.Title };
            app = new MacOSHost(window, inputSource, CreateApp, options, CreateGraphicsDrivers(), CreateRegistry(), CreateMusicDecoders());
            window.AcceptsMouseMovedEvents = true;
            window.Center();
            if (options.StartFullScreen && !options.UseNativeFullScreen)
                app.SetFullScreen(true);
            window.MakeKeyAndOrderFront(null);
            window.MakeFirstResponder(window.ContentView);
            app.Start();
        }

        public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender)
        {
            return true;
        }

        public override void WillTerminate(NSNotification notification)
        {
            app?.Dispose();
            app = null;
            window?.Dispose();
            window = null;
        }

        public override void DidBecomeActive(NSNotification notification)
        {
            app?.SetActive(true);
        }

        public override void DidResignActive(NSNotification notification)
        {
            app?.SetActive(false);
        }

        private void ConfigureApplicationMenu(MacOSHostOptions options)
        {
            NSMenu mainMenu = new();
            NSMenuItem appMenuItem = new();
            NSMenu appMenu = new();
            NSMenuItem quitItem = new("Quit " + options.Title, new Selector("terminate:"), "q")
            {
                Target = NSApplication.SharedApplication
            };
            appMenu.AddItem(quitItem);
            appMenuItem.Submenu = appMenu;
            mainMenu.AddItem(appMenuItem);
            NSMenuItem viewMenuItem = new() { Title = "View" };
            NSMenu viewMenu = new("View");
            viewMenu.AddItem(new NSMenuItem("Enter Full Screen", new Selector("toggleFullScreen:"), "f")
            {
                KeyEquivalentModifierMask = NSEventModifierMask.ControlKeyMask | NSEventModifierMask.CommandKeyMask
            });
            viewMenuItem.Submenu = viewMenu;
            mainMenu.AddItem(viewMenuItem);
            NSApplication.SharedApplication.MainMenu = mainMenu;
        }
    }
}
