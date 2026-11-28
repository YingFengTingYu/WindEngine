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
            ConfigureApplicationMenu();
            CGRect frame = new(0, 0, HostOptions.Width, HostOptions.Height);
            MacOSInputSource inputSource = new();
            window = new NSWindow(frame, NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
            {
                Title = HostOptions.Title
            };
            app = new MacOSHost(window, inputSource, CreateApp, HostOptions, CreateGraphicsDrivers(), CreateRegistry(), CreateMusicDecoders());
            window.AcceptsMouseMovedEvents = true;
            window.Center();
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

        private void ConfigureApplicationMenu()
        {
            NSMenu mainMenu = new();
            NSMenuItem appMenuItem = new();
            NSMenu appMenu = new();
            NSMenuItem quitItem = new("Quit " + HostOptions.Title, new Selector("terminate:"), "q")
            {
                Target = NSApplication.SharedApplication
            };
            appMenu.AddItem(quitItem);
            appMenuItem.Submenu = appMenu;
            mainMenu.AddItem(appMenuItem);
            NSApplication.SharedApplication.MainMenu = mainMenu;
        }
    }
}
