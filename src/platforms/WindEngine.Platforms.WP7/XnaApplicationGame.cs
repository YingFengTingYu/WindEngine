using System;
using System.Globalization;
using Microsoft.Xna.Framework;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Xna;

namespace WindEngine.Platforms.WP7
{
    /// <summary>Drives a WindEngine application from XNA. Application.Tick owns the complete render frame.</summary>
    public abstract class XnaApplicationGame : XnaHost
    {
        private Application application;
        private XnaAudioDevice audio;
        private PhoneTextInput keyboard;
        private PhoneInteraction interaction;
#if WP7_PHONE_SERVICES
        private App.Services.SystemNotifications notifications;
#endif

        public bool EnableBackgroundPreparation { get; set; } = true;
        protected PhoneAssetStorage? Assets { get; private set; }

        protected abstract Application CreateApplication(AppHostServices services);

        protected sealed override void LoadGame(XnaGraphicsDriver driver)
        {
            ((PhoneInput)Input).QueueEvents = true;
            var saves = new PhoneUserData();
            audio = new XnaAudioDevice();
            keyboard = new PhoneTextInput((PhoneInput)Input);
            interaction = new PhoneInteraction();
            var services = new AppHostServices(driver, Input, new UserDataRegistry(saves), _ => { })
            {
                Presentation = PresentationHost.System("XNA owns the game loop and device presentation.", 30, ceiling: () => 1 / TargetElapsedTime.TotalSeconds),
                TextInput = keyboard,
                Audio = audio,
                OpenResourceFile = PhoneAssetStorage.OpenTitle,
                ResourceFilesWorkerSafe = true,
                InstalledAssets = Assets = new PhoneAssetStorage(),
                Interaction = interaction.Create(),
#if WP7_PHONE_SERVICES
                Notifications = notifications = PhoneReminders.Create(),
#endif
                OpenMicrophoneAsync = PhoneMicrophone.OpenAsync,
                Storage = new GameStorage(saves, null, null),
                SystemLanguageProvider = () => CultureInfo.CurrentUICulture.Name,
                SupportsBackgroundPreparation = EnableBackgroundPreparation
            };
            application = AppHostServices.Create(CreateApplication, services);
            application.Resize(BackBufferWidth, BackBufferHeight, BackBufferWidth, BackBufferHeight);
#if WP7_PHONE_SERVICES
            PhoneReminders.Activate(notifications, LaunchParameters);
#endif
            application.Initialize();
        }

        protected override void UpdateGame(TimeSpan elapsed, bool backPressed)
        {
            if (!backPressed || keyboard.Showing || interaction.Showing) return;
            using (application.Loop.Enter())
            {
                // Touch and key events from this update can open or dismiss a screen.
                application.Input.FlushPendingEvents();
                if (application.ExitRequested || !application.UI.HandleBackButtonPress()) Exit();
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
            else if (IsActive && !keyboard.Showing && !interaction.Pump()) keyboard.Pump(application.Loop);
        }

        protected override void OnDeactivated(object sender, EventArgs args)
        {
            application?.SetActive(false);
            base.OnDeactivated(sender, args);
        }

        protected override void OnActivated(object sender, EventArgs args)
        {
            base.OnActivated(sender, args);
#if WP7_PHONE_SERVICES
            PhoneReminders.Activate(notifications, LaunchParameters);
#endif
            application?.SetActive(true);
        }

        protected sealed override void UnloadGame()
        {
            ((PhoneInput)Input).QueueEvents = false;
            Input.DiscardPendingInput();
            var current = application;
            application = null;
            keyboard = null;
#if WP7_PHONE_SERVICES
            notifications = null;
#endif
            try { current?.Dispose(); }
            finally
            {
                interaction?.Dispose();
                interaction = null;
                Assets?.Dispose();
                Assets = null;
                audio?.Dispose();
                audio = null;
            }
        }
    }
}
