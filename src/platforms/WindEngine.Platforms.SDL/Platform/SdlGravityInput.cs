using Vec3 = System.Numerics.Vector3;
using Silk.NET.SDL;

namespace WindEngine.Platforms.SDL
{
    internal unsafe sealed class SdlGravityInput(Sdl api)
    {
        private Sensor* sensor;
        private bool initialized;
        private GravityFilter filter;
        public Vec3? Value => filter.Value;

        public void Start()
        {
            if (initialized || api.InitSubSystem(Sdl.InitSensor) != 0) return;
            initialized = true;
            for (int index = 0, count = api.NumSensors(); index < count; index++)
            {
                if (api.SensorGetDeviceType(index) != SensorType.Accel) continue;
                sensor = api.SensorOpen(index);
                if (sensor != null) break;
            }
        }

        public void Handle(SensorEvent sample)
        {
            if (sensor == null || sample.Which != api.SensorGetInstanceID(sensor)) return;
            // SDL accelerometers report proper acceleration, directed upwards when stationary.
            double seconds = sample.TimestampUs != 0 ? sample.TimestampUs * 1e-6 : sample.Timestamp * 1e-3;
            filter.Update(new Vec3(-sample.Data[0], -sample.Data[1], -sample.Data[2]), seconds, fused: false);
        }

        public void Stop()
        {
            if (sensor != null)
            {
                api.SensorClose(sensor);
                sensor = null;
            }
            if (initialized) api.QuitSubSystem(Sdl.InitSensor);
            initialized = false;
            filter = default;
        }
    }
}
