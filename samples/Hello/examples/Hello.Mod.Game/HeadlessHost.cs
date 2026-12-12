using WindEngine.App.Storage;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace Hello.Mod.Game
{
    internal sealed class HeadlessHost : IGraphicsDriverHost, IInputSource, IRegistry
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
        public InputGamePadState GetGamePadState() => default;
        public InputMouseState GetMouseState() => default;
        public IReadOnlyList<InputTouch> GetTouchState() => [];
        public void SetTouchDisplaySize(int width, int height) { }

        public bool? GetBool(string name) => null;
        public int? GetInt(string name) => null;
        public double? GetDouble(string name) => null;
        public void SetBool(string name, bool value) { }
        public void SetInt(string name, int value) { }
        public void SetDouble(string name, double value) { }
    }
}
