using WindEngine.Input;
using Vec3 = System.Numerics.Vector3;
using global::Android.Content;
using global::Android.Hardware;
using global::Android.Views;

namespace WindEngine.Platforms.Android.Input
{
    internal sealed class AndroidGravityInput(EngineActivity activity) : Java.Lang.Object, ISensorEventListener
    {
        private readonly Lock sync = new();
        private SensorManager manager;
        private bool active;
        private GravityFilter filter;
        private Vec3? gravity;

        public Vec3? Read()
        {
            lock (sync) return gravity;
        }

        public void Start()
        {
            if (active) return;
            manager ??= activity.GetSystemService(Context.SensorService) as SensorManager;
            active = Register(SensorType.Gravity) || Register(SensorType.Accelerometer);
        }

        private bool Register(SensorType type)
        {
            using var sensor = manager?.GetDefaultSensor(type);
            return sensor != null && manager.RegisterListener(this, sensor, SensorDelay.Game);
        }

        public void Stop()
        {
            if (active) manager.UnregisterListener(this);
            active = false;
            filter = default;
            lock (sync) gravity = null;
        }

        public void OnAccuracyChanged(Sensor sensor, SensorStatus accuracy) { }

        public void OnSensorChanged(SensorEvent sample)
        {
            if (!active || sample?.Values is not { Count: >= 3 } values) return;
            filter.Update(new Vec3(-values[0], -values[1], -values[2]), sample.Timestamp * 1e-9,
                sample.Sensor?.Type == SensorType.Gravity);
            var rotation = OperatingSystem.IsAndroidVersionAtLeast(30) ? activity.Display?.Rotation : activity.WindowManager?.DefaultDisplay?.Rotation;
            lock (sync)
            {
                gravity = filter.Value is Vec3 value ? GravityFilter.Rotate(value, (int)(rotation ?? SurfaceOrientation.Rotation0)) : null;
            }
        }
    }
}
