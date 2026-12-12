using WindEngine.Input;
using WindEngine.App;
using CoreMotion;
using Vec3 = System.Numerics.Vector3;
using UIKit;

namespace WindEngine.Platforms.MacCatalyst.Input
{
    internal sealed class AppleGravityInput(UIWindow window) : IDisposable
    {
        private readonly CMMotionManager motion = new()
        {
            DeviceMotionUpdateInterval = 1d / 60,
            AccelerometerUpdateInterval = 1d / 60
        };
        private GravityFilter filter;

        public void SetActive(bool active)
        {
            if (!active)
            {
                if (motion.DeviceMotionActive) motion.StopDeviceMotionUpdates();
                if (motion.AccelerometerActive) motion.StopAccelerometerUpdates();
                filter = default;
            }
            else if (motion.DeviceMotionAvailable)
            {
                motion.StartDeviceMotionUpdates(CMAttitudeReferenceFrame.XArbitraryZVertical);
            }
            else if (motion.AccelerometerAvailable)
            {
                motion.StartAccelerometerUpdates();
            }
        }

        public Vec3? Read()
        {
            if (motion.DeviceMotionActive)
            {
                using var sample = motion.DeviceMotion;
                if (sample != null) Update(sample.Gravity, sample.Timestamp, fused: true);
            }
            else if (motion.AccelerometerActive)
            {
                using var sample = motion.AccelerometerData;
                if (sample != null) Update(sample.Acceleration, sample.Timestamp, fused: false);
            }

            if (filter.Value is not Vec3 gravity) return null;
            UIWindowScene? scene = window.WindowScene;
            var orientation = OperatingSystem.IsIOSVersionAtLeast(26) || OperatingSystem.IsMacCatalystVersionAtLeast(26)
                ? scene?.EffectiveGeometry.InterfaceOrientation
                : scene?.InterfaceOrientation;
            int turns = orientation switch
            {
                UIInterfaceOrientation.LandscapeLeft => 1,
                UIInterfaceOrientation.PortraitUpsideDown => 2,
                UIInterfaceOrientation.LandscapeRight => 3,
                _ => 0
            };
            return GravityFilter.Rotate(gravity, turns);
        }

        private void Update(CMAcceleration sample, double seconds, bool fused)
        {
            var gravity = new Vec3((float)sample.X, (float)sample.Y, (float)sample.Z);
            filter.Update(gravity * InputDispatcher.StandardGravity, seconds, fused);
        }

        public void Dispose()
        {
            SetActive(false);
            motion.Dispose();
        }
    }
}
