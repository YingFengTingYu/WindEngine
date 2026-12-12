using WindEngine.Input;
namespace WindEngine.Graphics.Metal
{
    public interface IMetalGraphicsHost
    {
        int DrawableWidth { get; }

        int DrawableHeight { get; }

        int DisplayWidth { get; }

        int DisplayHeight { get; }

        bool CanToggleFullScreen => false;
        bool IsFullScreen { get; }

        void SetPreferredWindowSize(int width, int height);
        void SetFullScreen(bool isFullScreen);
        void ToggleFullScreen();
        void SetSystemCursor(MouseCursorType cursorType);
        void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY);
        void InvokeOnMainThread(Action action);
        T InvokeOnMainThread<T>(Func<T> action);
    }
}
