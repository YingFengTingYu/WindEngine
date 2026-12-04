using CoreHaptics;
using GameController;

namespace WindEngine.Platforms.tvOS
{
    internal sealed partial class TVOSGamepad
    {
        private readonly AppleGamepadHaptics haptics = new();
        private GCController Find(int id)
        {
            foreach (var pad in GCController.Controllers)
                if (deviceIds.TryGetValue(pad.Handle, out int found) && found == id) return pad;
            return null;
        }
        public GamepadCapabilities GetCapabilities(int id) => AppleGamepadHaptics.Describe(Find(id));
        public bool SetVibration(int id, float low, float high, TimeSpan duration) => haptics.Play(Find(id), low, high, duration);
        public void SetVibration(int id, TimeSpan duration) => SetVibration(id, 0.5f, 0.5f, duration);
        public void StopVibration() => haptics.Clear();

    }
}
