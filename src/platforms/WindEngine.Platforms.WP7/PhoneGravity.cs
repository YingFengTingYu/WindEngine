#if WP7_PHONE_SERVICES
using System;
using Microsoft.Devices.Sensors;
using Microsoft.Xna.Framework;
using WindEngine.Input;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Platforms.WP7
{
    internal sealed class PhoneGravity
    {
        private Motion motion;
        private Accelerometer accelerometer;
        private GravityFilter filter;
        private bool attempted;

        internal Vec3? Read(DisplayOrientation orientation)
        {
            // Read on the game thread. A failed device is retried only after reactivation.
            if (!attempted)
            {
                attempted = true;
                try
                {
                    if (Motion.IsSupported)
                    {
                        motion = new Motion();
                        motion.Start();
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Stop(ref motion); }
                if (motion == null) StartAccelerometer();
            }
            try
            {
                if (motion != null)
                {
                    if (!motion.IsDataValid) return null;
                    var reading = motion.CurrentValue;
                    Update(reading.Gravity, reading.Timestamp, true);
                }
                else
                {
                    if (accelerometer == null || !accelerometer.IsDataValid) return null;
                    var reading = accelerometer.CurrentValue;
                    Update(reading.Acceleration, reading.Timestamp, false);
                }
                int turns = orientation == DisplayOrientation.LandscapeLeft ? 1 :
                    orientation == DisplayOrientation.LandscapeRight ? -1 : 0;
                return filter.Value is Vec3 value ? GravityFilter.Rotate(value, turns) : null;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                filter = default;
                if (motion != null) { Stop(ref motion); StartAccelerometer(); }
                else Stop(ref accelerometer);
                return null;
            }
        }

        private void StartAccelerometer()
        {
            try
            {
                if (!Accelerometer.IsSupported) return;
                accelerometer = new Accelerometer();
                accelerometer.Start();
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Stop(ref accelerometer); }
        }

        private void Update(Microsoft.Xna.Framework.Vector3 sample, DateTimeOffset timestamp, bool fused)
        {
            float g = InputDispatcher.StandardGravity;
            filter.Update(new Vec3(sample.X * g, sample.Y * g, sample.Z * g),
                timestamp.Ticks / (double)TimeSpan.TicksPerSecond, fused);
        }

        private static void Stop<T>(ref T sensor) where T : class, IDisposable
        {
            var old = sensor;
            sensor = null;
            if (old == null) return;
            try
            {
                if (old is Motion m) m.Stop();
                else if (old is Accelerometer a) a.Stop();
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            finally { old.Dispose(); }
        }

        internal void Reset()
        {
            attempted = false;
            filter = default;
            Stop(ref motion);
            Stop(ref accelerometer);
        }
    }
}
#endif
