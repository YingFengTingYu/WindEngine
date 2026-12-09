using AppKit;
using CoreGraphics;
using Foundation;

namespace WindEngine.Platforms.macOS
{
    internal sealed class MacOSGameWindow(CGRect frame) : NSWindow(frame,
        NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable,
        NSBackingStore.Buffered, false)
    {
        internal MacOSHost? BorderlessFullScreenHost { get; set; }

        // The custom full-screen window has no title bar but still needs keyboard focus.
        public override bool CanBecomeKeyWindow => true;
        public override bool CanBecomeMainWindow => true;

        internal void ToggleNativeFullScreen() => base.ToggleFullScreen(null);

        public override void ToggleFullScreen(NSObject? sender)
        {
            if (BorderlessFullScreenHost is { } host)
                host.ToggleFullScreen();
            else
                base.ToggleFullScreen(sender);
        }

        public override bool ValidateMenuItem(NSMenuItem item)
        {
            if (BorderlessFullScreenHost is not { } host || item.Action?.Name != "toggleFullScreen:")
                return base.ValidateMenuItem(item);

            // AppKit's default validation uses the native window style, which
            // does not represent fullscreen for a borderless game window.
            item.Title = host.IsFullScreen ? "Exit Full Screen" : "Enter Full Screen";
            return true;
        }
    }
}
