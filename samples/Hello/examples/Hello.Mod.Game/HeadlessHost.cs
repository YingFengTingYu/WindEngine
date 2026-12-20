using WindEngine.Input;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace Hello.Mod.Game
{
    internal sealed class HeadlessHost : IGraphicsDriverHost, IInputSource
    {
        public nint WindowHandle => 0;
        public int BackBufferWidth => 64;
        public int BackBufferHeight => 16;
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool IsFullScreen => false;
        public bool IsRenderThread => true;
        public void InvokeOnRenderThread(Action action) => action();
        public T InvokeOnRenderThread<T>(Func<T> action) => action();
        public void SetPreferredWindowSize(int width, int height) { }
        public void SetFullScreen(bool fullScreen) { }
        public void ToggleFullScreen() { }

        public InputKeyboardState Keyboard { get; set; } = InputKeyboardState.Empty;
        public int? MaximumTouchCount => 0;
        public InputKeyboardState GetKeyboardState() => Keyboard;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => [];
    }
}
