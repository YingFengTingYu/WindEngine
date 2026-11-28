using CoreHaptics;
using GameController;

namespace WindEngine.Platforms.tvOS
{
    internal sealed partial class TVOSGamepad
    {
        private CHHapticEngine? hapticEngine;
        private ICHHapticPatternPlayer? hapticPlayer;
        public void SetVibration(int deviceId, TimeSpan duration)
        {
            if (deviceId != generation)
            {
                return;
            }

            if (duration <= TimeSpan.Zero)
            {
                StopVibration();
                return;
            }

            if (!OperatingSystem.IsTvOSVersionAtLeast(14))
            {
                return;
            }

            try
            {
                if (hapticEngine == null)
                {
                    foreach (GCController controller in GCController.Controllers)
                    {
                        if (controller.Handle == controllerHandle && controller.Haptics?.SupportedLocalities.Count > 0)
                        {
                            hapticEngine = controller.Haptics.CreateEngine(GCHapticsLocality.Default) as CHHapticEngine;
                            break;
                        }
                    }
                }

                if (hapticEngine == null)
                {
                    return;
                }

                hapticEngine.PlaysHapticsOnly = true;
                hapticEngine.AutoShutdownEnabled = true;
                if (!hapticEngine.Start(out _))
                {
                    StopVibration();
                    return;
                }

                hapticPlayer?.Stop(0, out _);
                hapticPlayer?.Dispose();
                hapticPlayer = null;
                using CHHapticEventParameter intensity = new(CHHapticEventParameterId.HapticIntensity, 0.5f);
                using CHHapticEvent pulse = new(CHHapticEventType.HapticContinuous, [intensity], 0, Math.Clamp(duration.TotalSeconds, 0.001, 5));
                using CHHapticPattern pattern = new([pulse], Array.Empty<CHHapticDynamicParameter>(), out _);
                hapticPlayer = hapticEngine.CreatePlayer(pattern, out _);
                if (hapticPlayer?.Start(0, out _) != true)
                {
                    StopVibration();
                }
            }
            catch (Exception ex)
            {
                StopVibration();
                System.Diagnostics.Trace.WriteLine($"Gamepad vibration failed: {ex.Message}");
            }
        }

        internal void StopVibration()
        {
            hapticPlayer?.Stop(0, out _);
            hapticPlayer?.Dispose();
            hapticPlayer = null;
            hapticEngine?.Stop(completionHandler: null);
            hapticEngine?.Dispose();
            hapticEngine = null;
        }
    }
}
