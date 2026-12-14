using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;

namespace WindEngine.Platforms.WP7
{
    /// <summary>XNA owns the device, back buffer, frame clock and presentation.</summary>
    public abstract class XnaGame : Game, IGraphicsDriverHost
    {
        private readonly GraphicsDeviceManager manager;
        private readonly PhoneInput input = new();
        private readonly Queue<Action> pending = new();
        private int threadId;
        private bool accepting;

        protected XnaGame()
        {
            manager = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.Reach,
                PreferredBackBufferWidth = 800,
                PreferredBackBufferHeight = 480,
                SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight,
                IsFullScreen = true
            };
            TargetElapsedTime = TimeSpan.FromTicks(333333);
        }

        public RenderContext Context { get; private set; }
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

        protected virtual void LoadGraphics() { }
        protected virtual void UnloadGraphics() { }
        protected abstract void UpdateGame(TimeSpan elapsed, bool backPressed);
        protected abstract void DrawGame(DrawingContext graphics);

        protected sealed override void LoadContent()
        {
            base.LoadContent();
            threadId = Thread.CurrentThread.ManagedThreadId;
            var driver = new XnaGraphicsDriver(GraphicsDevice, this);
            try
            {
                Context = new RenderContext(driver);
                lock (pending) accepting = true;
                LoadGraphics();
            }
            catch
            {
                if (Context == null) driver.Dispose();
                else Release();
                throw;
            }
        }

        protected sealed override void Update(GameTime gameTime)
        {
            Drain();
            if (IsActive) UpdateGame(gameTime.ElapsedGameTime, input.Poll());
            base.Update(gameTime);
        }

        protected sealed override void Draw(GameTime gameTime)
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
            base.Draw(gameTime);
        }

        protected override void OnDeactivated(object sender, EventArgs args)
        {
            lock (pending) accepting = false;
            Drain();
            input.DiscardPendingInput();
            base.OnDeactivated(sender, args);
        }

        protected override void OnActivated(object sender, EventArgs args)
        {
            lock (pending) accepting = Context != null;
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
            lock (pending) accepting = false;
            Drain();
            if (Context == null) return;
            try { UnloadGraphics(); }
            finally
            {
                var context = Context;
                Context = null;
                context.Dispose();
                threadId = 0;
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
