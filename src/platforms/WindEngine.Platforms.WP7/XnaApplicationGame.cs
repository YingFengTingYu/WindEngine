using System;
using System.Globalization;
using Microsoft.Xna.Framework;
using WindEngine.App;
using WindEngine.App.Storage;

namespace WindEngine.Platforms.WP7
{
    /// <summary>Drives a WindEngine application from XNA. Application.Tick owns the complete render frame.</summary>
    public abstract class XnaApplicationGame : XnaHost
    {
        private Application application;
        private XnaAudioDevice audio;

        protected abstract Application CreateApplication(AppHostServices services);

        protected sealed override void LoadGame(XnaGraphicsDriver driver)
        {
            ((PhoneInput)Input).QueueEvents = true;
            var saves = new PhoneUserData();
            audio = new XnaAudioDevice();
            var services = new AppHostServices(driver, Input, new UserDataRegistry(saves), _ => { }, Audio: audio)
            {
                OpenResourceFile = TitleContainer.OpenStream,
                Storage = new GameStorage(saves, null, null),
                SystemLanguageProvider = () => CultureInfo.CurrentUICulture.Name,
                SupportsBackgroundPreparation = false
            };
            application = AppHostServices.Create(CreateApplication, services);
            application.Resize(BackBufferWidth, BackBufferHeight, BackBufferWidth, BackBufferHeight);
            application.Initialize();
        }

        protected override void UpdateGame(TimeSpan elapsed, bool backPressed)
        {
            if (!backPressed) return;
            using (application.Loop.Enter())
            {
                if (!application.UI.HandleBackButtonPress()) Exit();
            }
        }

        protected sealed override void DrawFrame(TimeSpan elapsed)
        {
            if (!IsActive) return;
            // XNA can rotate or reset the device inside ApplyChanges. Resize outside engine callbacks.
            int width = BackBufferWidth, height = BackBufferHeight;
            if (width <= 0 || height <= 0) return;
            if (application.Viewport.PixelWidth != width || application.Viewport.PixelHeight != height)
                application.Resize(width, height, width, height);
            application.Tick(elapsed);
            if (application.ExitRequested) Exit();
        }

        protected override void OnDeactivated(object sender, EventArgs args)
        {
            application?.SetActive(false);
            base.OnDeactivated(sender, args);
        }

        protected override void OnActivated(object sender, EventArgs args)
        {
            base.OnActivated(sender, args);
            application?.SetActive(true);
        }

        protected sealed override void UnloadGame()
        {
            ((PhoneInput)Input).QueueEvents = false;
            Input.DiscardPendingInput();
            var current = application;
            application = null;
            try { current?.Dispose(); }
            finally
            {
                audio?.Dispose();
                audio = null;
            }
        }
    }
}
