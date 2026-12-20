using WindEngine.Platforms.Android.Input;
using WindEngine.Platforms.Android.Platform;
using Application = WindEngine.App.Application;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Android.Audio;
using global::Android.Content.PM;
using global::Android.Content;
using global::Android.Content.Res;
using global::Android.OS;
using global::Android.Runtime;
using global::Android.Text;
using global::Android.Views;
using global::Android.Views.InputMethods;
using global::Android.Window;
using global::Android.Widget;
using Java.Lang;
using WindEngine;
using AndroidFormat = global::Android.Graphics.Format;
using Exception = System.Exception;
using Math = System.Math;

namespace WindEngine.Platforms.Android
{
    public abstract class EngineActivity : global::Android.App.Activity
    {
        private const long GraphicsContextRestartGuardMilliseconds = 30000;
        private const string GraphicsContextRestartTimestampExtra = "WindEngine.GRAPHICS_CONTEXT_RESTART_TIMESTAMP";
        private readonly Lock applicationSync = new();
        internal volatile bool InMultiWindow;
        private AndroidHost hostedApplication;
        private EngineSurfaceView surfaceView;
        private FrameLayout rootView;
        private BackInvokedCallback backInvokedCallback;
        private bool graphicsContextRestartRequested;
        protected abstract Application CreateApp(AppHostServices services);
        protected virtual AndroidHostOptions HostOptions => new();
        internal AndroidGravityInput GravityInput { get; private set; }

        protected virtual AndroidGraphicsDrivers CreateGraphicsDrivers() => AndroidGraphicsDrivers.CreateDefault();
        internal AndroidNotifications LocalNotifications { get; private set; }
        protected override void OnNewIntent(Intent? intent)
        {
            base.OnNewIntent(intent);
            LocalNotifications?.TakeActivation(intent);
        }
        internal AndroidInteraction Interaction { get; private set; }
        internal GameStorage Storage { get; private set; }
        protected virtual IRegistry CreateRegistry()
        {
            var user = (DirectoryUserData)Storage.UserData;
            user.ImportLegacySettings(FilesDir.AbsolutePath);
            return new UserDataRegistry(user);
        }
        protected virtual MusicDecoderRegistry CreateMusicDecoders() => MusicDecoderRegistry.CreateDefault();
        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
            InMultiWindow = OperatingSystem.IsAndroidVersionAtLeast(24) && IsInMultiWindowMode;
            if (HostOptions.EnableGravity) GravityInput = new AndroidGravityInput(this);
            Interaction = new AndroidInteraction(this);
            LocalNotifications = new AndroidNotifications(this);
            LocalNotifications.TakeActivation(Intent);
            Storage = GameStorage.FromRoots(FilesDir.AbsolutePath, CacheDir.AbsolutePath, NoBackupFilesDir.AbsolutePath);
            Window?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);
            HideSystemUi();
            surfaceView = new EngineSurfaceView(this);
            rootView = new FrameLayout(this);
            rootView.AddView(surfaceView, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            SetContentView(rootView);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                backInvokedCallback = new BackInvokedCallback(this);
                OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(IOnBackInvokedDispatcher.PriorityDefault, backInvokedCallback);
            }
        }

        protected override void OnResume()
        {
            base.OnResume();
            GravityInput?.Start();
            HideSystemUi();
            surfaceView?.ResumeRendering();
        }

        protected override void OnPause()
        {
            GravityInput?.Stop();
            surfaceView?.PauseRendering();
            base.OnPause();
        }

        private const int MicrophonePermissionRequest = 0x574d;
        private TaskCompletionSource<bool> microphonePermission;

        internal async Task<IMicrophoneCapture> OpenMicrophoneAsync()
        {
            var granted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUiThread(() =>
            {
                if (IsDestroyed || IsFinishing) { granted.TrySetCanceled(); return; }
                if (CheckSelfPermission(global::Android.Manifest.Permission.RecordAudio) == Permission.Granted)
                {
                    granted.SetResult(true);
                    return;
                }
                microphonePermission = granted;
                try { RequestPermissions([global::Android.Manifest.Permission.RecordAudio], MicrophonePermissionRequest); }
                catch (System.Exception error) { microphonePermission = null; granted.TrySetException(error); }
            });
            if (!await granted.Task.ConfigureAwait(false)) throw new UnauthorizedAccessException("Microphone permission was denied.");
            return new AndroidMicrophone();
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (LocalNotifications.CompletePermission(requestCode)) return;
            if (requestCode != MicrophonePermissionRequest) return;
            var pending = microphonePermission;
            microphonePermission = null;
            pending?.TrySetResult(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
        }

        protected override void OnDestroy()
        {
            GravityInput?.Stop();
            GravityInput?.Dispose();
            if (OperatingSystem.IsAndroidVersionAtLeast(33) && backInvokedCallback != null)
            {
                OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(backInvokedCallback);
                backInvokedCallback.Dispose();
                backInvokedCallback = null;
            }

            LocalNotifications?.Close();
            microphonePermission?.TrySetCanceled();
            microphonePermission = null;
            Interaction?.Close();
            surfaceView?.DisposeApplication(true);
            surfaceView = null;
            rootView = null;
            base.OnDestroy();
        }

#pragma warning disable CA1422
        protected override void OnActivityResult(int requestCode, global::Android.App.Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            Interaction?.Complete(requestCode, resultCode, data);
        }

        public override void OnBackPressed()
        {
            HandleBackPressed();
        }

#pragma warning restore CA1422
        public override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            HideSystemUi();
            hostedApplication?.Application?.Cursor.Refresh();
        }

        // Android 7.0 and 7.1 dispatch the legacy callback; newer versions dispatch the configuration overload.
#pragma warning disable CA1422
        public override void OnMultiWindowModeChanged(bool isInMultiWindowMode)
        {
            InMultiWindow = isInMultiWindowMode;
            base.OnMultiWindowModeChanged(isInMultiWindowMode);
            if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                HideSystemUi();
            }
        }

#pragma warning restore CA1422
        public override void OnMultiWindowModeChanged(bool isInMultiWindowMode, Configuration? newConfig)
        {
            InMultiWindow = isInMultiWindowMode;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                base.OnMultiWindowModeChanged(isInMultiWindowMode, newConfig);
            }

            HideSystemUi();
        }

        private void HandleBackPressed()
        {
            // 连续返回也必须经过游戏输入，由当前界面决定取消、返回或确认退出。
            surfaceView?.DispatchBackButton();
        }

        internal void RequestExit() => RunOnUiThread(() =>
        {
            if (!IsFinishing && !IsDestroyed)
            {
                FinishAndRemoveTask();
            }
        });
        public override void OnWindowFocusChanged(bool hasFocus)
        {
            base.OnWindowFocusChanged(hasFocus);
            surfaceView?.SetWindowFocused(hasFocus);
            if (hasFocus)
            {
                HideSystemUi();
            }
        }

        internal Task ShowFatalError(string title, Exception exception, Action onFinished = null, bool exitOnDismiss = true)
        {
            AndroidLog.Error("WindEngine", $"{title}: {exception}");
            if (IsFinishing || IsDestroyed)
            {
                onFinished?.Invoke();
                return Task.CompletedTask;
            }

            TaskCompletionSource completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RunOnUiThread(() =>
            {
                if (IsFinishing || IsDestroyed)
                {
                    onFinished?.Invoke();
                    completionSource.TrySetResult();
                    return;
                }

                try
                {
                    global::Android.App.AlertDialog dialog = new global::Android.App.AlertDialog.Builder(this).SetTitle(title).SetMessage(exception.ToString()).SetCancelable(false).SetPositiveButton(global::Android.Resource.String.Ok, (_, _) => { if (exitOnDismiss) RequestExit(); }).SetNegativeButton(global::Android.Resource.String.Copy, (IDialogInterfaceOnClickListener)null).SetOnCancelListener(null).SetOnDismissListener(new DialogDismissListener(() =>
                    {
                        onFinished?.Invoke();
                        completionSource.TrySetResult();
                    })).Create();
                    dialog.Show();
                    global::Android.Widget.Button copyButton = dialog.GetButton((int)global::Android.Content.DialogButtonType.Negative)!;
                    copyButton.Click += (_, _) => CopyToClipboard(title, exception.ToString());
                }
                catch (Exception dialogException)
                {
                    AndroidLog.Error("WindEngine", $"Failed to show fatal error dialog: {dialogException}");
                    onFinished?.Invoke();
                    completionSource.TrySetResult();
                    if (exitOnDismiss) RequestExit();
                }
            });
            return completionSource.Task;
        }

        internal bool TryRestartAfterGraphicsContextLoss(Exception exception)
        {
            if (graphicsContextRestartRequested)
            {
                return true;
            }

            long now = SystemClock.ElapsedRealtime();
            long previousRestart = Intent?.GetLongExtra(GraphicsContextRestartTimestampExtra, 0) ?? 0;
            if (previousRestart > 0 && now - previousRestart <= GraphicsContextRestartGuardMilliseconds)
            {
                AndroidLog.Error("WindEngine", $"EGL context loss recurred inside the restart guard window: {exception}");
                return false;
            }

            graphicsContextRestartRequested = true;
            RunOnUiThread(() =>
            {
                try
                {
                    Intent restartIntent = Intent.MakeRestartActivityTask(ComponentName);
                    restartIntent.PutExtra(GraphicsContextRestartTimestampExtra, now);
                    Intent.PutExtra(GraphicsContextRestartTimestampExtra, now);
                    Recreate();
                    AndroidLog.Info("WindEngine", "Recreating the activity to rebuild the lost graphics context.");
                }
                catch (Exception restartException)
                {
                    graphicsContextRestartRequested = false;
                    _ = ShowFatalError("Android DrawingContext Context Recovery Error", restartException);
                }
            });
            return true;
        }

        private static void CopyToClipboard(string label, string text)
        {
            global::Android.Content.ClipboardManager clipboardManager = (global::Android.Content.ClipboardManager)global::Android.App.Application.Context.GetSystemService(Context.ClipboardService);
            if (clipboardManager != null)
            {
                clipboardManager.PrimaryClip = ClipData.NewPlainText(label, text);
            }
        }

        private void HideSystemUi()
        {
            if (Window?.DecorView == null)
            {
                return;
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                WindowManagerLayoutParams attributes = Window.Attributes;
                attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
                Window.Attributes = attributes;
            }

#pragma warning disable CA1422
            Window.DecorView.SystemUiFlags = SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.ImmersiveSticky | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutStable;
#pragma warning restore CA1422
        }

        internal AndroidHost GetOrCreateApplication(nint window, int width, int height)
        {
            lock (applicationSync)
            {
                if (hostedApplication == null)
                {
                    hostedApplication = new AndroidHost(this, CreateApp, HostOptions, CreateGraphicsDrivers(), CreateRegistry(), CreateMusicDecoders(), window, width, height);
                }
                else
                {
                    hostedApplication.AttachSurface(window, width, height);
                }

                return hostedApplication;
            }
        }

        internal void DestroyHostedApplication()
        {
            lock (applicationSync)
            {
                hostedApplication?.Dispose();
                hostedApplication = null;
            }
        }

        private sealed class DialogDismissListener : Java.Lang.Object, IDialogInterfaceOnDismissListener
        {
            private readonly Action onDismiss;
            public DialogDismissListener(Action onDismiss)
            {
                this.onDismiss = onDismiss;
            }

            public void OnDismiss(IDialogInterface dialog)
            {
                onDismiss();
            }
        }

        private sealed class BackInvokedCallback : Java.Lang.Object, IOnBackInvokedCallback
        {
            private readonly EngineActivity owner;
            public BackInvokedCallback(EngineActivity owner)
            {
                this.owner = owner;
            }

            public void OnBackInvoked()
            {
                owner.HandleBackPressed();
            }
        }
    }
}
