using AppKit;
using CoreGraphics;
using Foundation;

namespace WindEngine.Platforms.macOS
{
    internal sealed class MacOSGameWindow(CGRect frame) : NSWindow(frame,
        NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable,
        NSBackingStore.Buffered, false)
    {
        internal Action? ExitCustomFullScreen { get; set; }

        // The custom full-screen window has no title bar but still needs keyboard focus.
        public override bool CanBecomeKeyWindow => true;
        public override bool CanBecomeMainWindow => true;

        internal void ToggleNativeFullScreen() => base.ToggleFullScreen(null);

        public override void ToggleFullScreen(NSObject? sender)
        {
            // The green button and View menu use AppKit fullscreen. If the
            // game already entered borderless fullscreen, the same action exits it.
            if (ExitCustomFullScreen is { } exit)
                exit();
            else
                base.ToggleFullScreen(sender);
        }
    }
}
