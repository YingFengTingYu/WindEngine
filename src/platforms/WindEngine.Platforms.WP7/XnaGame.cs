using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Xna;
using WindEngine.Input;

namespace WindEngine.Platforms.WP7
{
    /// <summary>A drawing-only game. The host owns the render context and opens each frame.</summary>
    public abstract class XnaGame : XnaHost
    {
        public RenderContext? Context { get; private set; }

        protected virtual void LoadGraphics() { }
        protected virtual void UnloadGraphics() { }
        protected abstract void DrawGame(DrawingContext graphics);

        protected sealed override void LoadGame(XnaGraphicsDriver driver)
        {
            Context = new RenderContext(driver);
            LoadGraphics();
        }

        protected sealed override void DrawFrame(TimeSpan elapsed)
        {
            var driver = Context.GraphicsDriver;
            var screen = Context.BorrowGraphics();
            try
            {
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                try { DrawGame(screen.Graphics); }
                finally { driver.EndFrame(); }
            }
            finally { screen.Dispose(); }
        }

        protected sealed override void UnloadGame()
        {
            var context = Context;
            if (context == null) return;
            try { UnloadGraphics(); }
            finally { Context = null; context.Dispose(); }
        }
    }

    /// <summary>XNA owns the device, back buffer, frame clock and presentation.</summary>
    public abstract class XnaHost : Game, IGraphicsDriverHost, IXnaOrientationHost
    {
        private readonly GraphicsDeviceManager manager;
        private readonly PhoneInput input = new();
        private readonly Queue<Action> pending = new();
        private int threadId;
        private bool accepting;

        private XnaGraphicsDriver driver;
#if WP7_PHONE_SERVICES
        private readonly PhoneGravity gravity = new();
        public bool EnableGravity { get; set; }

        private void ResetGravity()
        {
            gravity.Reset();
            input.Gravity = null;
        }
#endif

        protected XnaHost()
        {
            manager = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = Microsoft.Xna.Framework.Graphics.GraphicsProfile.Reach,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                PreferredBackBufferWidth = 800,
                PreferredBackBufferHeight = 480,
                SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight,
                IsFullScreen = true
            };
            TargetElapsedTime = TimeSpan.FromTicks(333333);
        }

        /// <summary>Set before startup, or call ApplyScreenChanges after changing this at runtime.</summary>
        public RenderDisplayOrientation SupportedOrientations
        {
            get
            {
                var value = manager.SupportedOrientations;
                var result = RenderDisplayOrientation.Default;
                if ((value & DisplayOrientation.LandscapeLeft) != 0) result |= RenderDisplayOrientation.LandscapeLeft;
                if ((value & DisplayOrientation.LandscapeRight) != 0) result |= RenderDisplayOrientation.LandscapeRight;
                if ((value & DisplayOrientation.Portrait) != 0) result |= RenderDisplayOrientation.Portrait;
                return result;
            }
            set
            {
                const RenderDisplayOrientation landscape = RenderDisplayOrientation.LandscapeLeft | RenderDisplayOrientation.LandscapeRight;
                if ((value & ~(landscape | RenderDisplayOrientation.Portrait)) != 0)
                    throw new NotSupportedException("WP7 supports upright portrait and both landscape orientations.");
                if (value == RenderDisplayOrientation.Default) value = landscape;
                var next = DisplayOrientation.Default;
                if ((value & RenderDisplayOrientation.LandscapeLeft) != 0) next |= DisplayOrientation.LandscapeLeft;
                if ((value & RenderDisplayOrientation.LandscapeRight) != 0) next |= DisplayOrientation.LandscapeRight;
                if ((value & RenderDisplayOrientation.Portrait) != 0) next |= DisplayOrientation.Portrait;
                manager.SupportedOrientations = next;
            }
        }

        public IInputSource Input => input;
        public IntPtr WindowHandle => IntPtr.Zero;
        public int BackBufferWidth => GraphicsDevice.PresentationParameters.BackBufferWidth;
        public int BackBufferHeight => GraphicsDevice.PresentationParameters.BackBufferHeight;
        public int DisplayWidth => GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Width;
        public int DisplayHeight => GraphicsAdapter.DefaultAdapter.CurrentDisplayMode.Height;
        public bool IsRenderThread => Thread.CurrentThread.ManagedThreadId == threadId;
        public bool CanToggleFullScreen => false;
        public bool IsFullScreen => manager.IsFullScreen;
        public bool VerticalSync => manager.SynchronizeWithVerticalRetrace;

        protected abstract void LoadGame(XnaGraphicsDriver driver);
        protected abstract void UnloadGame();
        protected abstract void UpdateGame(TimeSpan elapsed, bool backPressed);
        protected abstract void DrawFrame(TimeSpan elapsed);

        protected sealed override void LoadContent()
        {
            base.LoadContent();
            threadId = Thread.CurrentThread.ManagedThreadId;
            try
            {
                driver = new XnaGraphicsDriver(GraphicsDevice, this);
                lock (pending) accepting = true;
                LoadGame(driver);
            }
            catch
            {
                Release();
                throw;
            }
        }

        protected sealed override void Update(GameTime gameTime)
        {
            Drain();
            if (IsActive)
            {
#if WP7_PHONE_SERVICES
                if (EnableGravity) input.Gravity = gravity.Read(Window.CurrentOrientation);
                else ResetGravity();
#endif
                UpdateGame(gameTime.ElapsedGameTime, input.Poll());
            }
            base.Update(gameTime);
        }

        protected sealed override void Draw(GameTime gameTime)
        {
            DrawFrame(gameTime.ElapsedGameTime);
            base.Draw(gameTime);
        }

        protected override void OnDeactivated(object sender, EventArgs args)
        {
#if WP7_PHONE_SERVICES
            ResetGravity();
#endif
            lock (pending) accepting = false;
            Drain();
            input.DiscardPendingInput();
            base.OnDeactivated(sender, args);
        }

        protected override void OnActivated(object sender, EventArgs args)
        {
            lock (pending) accepting = driver != null;
            base.OnActivated(sender, args);
        }

        public void InvokeOnRenderThread(Action action) => InvokeOnRenderThread(() => { action(); return true; });

        public T InvokeOnRenderThread<T>(Func<T> action)
        {
            if (IsRenderThread) return action();
            T value = default;
            Exception failure = null;
            using (var signal = new ManualResetEvent(false))
            {
                lock (pending)
                {
                    if (!accepting) throw new InvalidOperationException("Phone rendering is inactive.");
                    pending.Enqueue(() =>
                    {
                        try
                        {
                            if (!accepting) throw new InvalidOperationException("Phone rendering suspended.");
                            value = action();
                        }
                        catch (Exception error) { failure = error; }
                        finally { signal.Set(); }
                    });
                }
                signal.WaitOne();
            }
            if (failure != null) throw new InvalidOperationException("Render thread invocation failed.", failure);
            return value;
        }

        private void Drain()
        {
            while (true)
            {
                Action next;
                lock (pending)
                {
                    if (pending.Count == 0) return;
                    next = pending.Dequeue();
                }
                next();
            }
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException();
            manager.PreferredBackBufferWidth = width;
            manager.PreferredBackBufferHeight = height;
            manager.ApplyChanges();
        }

        public void SetFullScreen(bool fullScreen)
        {
            if (fullScreen != IsFullScreen) throw new NotSupportedException("WP7 owns the window.");
        }
        public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);

        private void Release()
        {
#if WP7_PHONE_SERVICES
            ResetGravity();
#endif
            lock (pending) accepting = false;
            Drain();
            var current = driver;
            driver = null;
            try { if (current != null) UnloadGame(); }
            finally
            {
                try { current?.Dispose(); }
                finally { threadId = 0; }
            }
        }

        protected sealed override void UnloadContent()
        {
            try { Release(); }
            finally { base.UnloadContent(); }
        }

        protected override void Dispose(bool disposing)
        {
            try { if (disposing) Release(); }
            finally { base.Dispose(disposing); }
        }
    }
}
