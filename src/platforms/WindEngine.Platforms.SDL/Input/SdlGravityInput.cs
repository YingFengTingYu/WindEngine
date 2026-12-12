using WindEngine.Input;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Platforms.SDL.Input
{
    internal unsafe sealed class SdlGravityInput
    {
        private SdlSensor* sensor;
        private bool initialized;
        private GravityFilter filter;
        public Vec3? Value => filter.Value;

        public void Start()
        {
            if (initialized || SdlNative.InitSubSystem(SdlNative.InitSensor) != 0) return;
            initialized = true;
            for (int index = 0, count = SdlNative.NumSensors(); index < count; index++)
            {
                if (SdlNative.SensorGetDeviceType(index) != SdlSensorType.Accelerometer) continue;
                sensor = SdlNative.SensorOpen(index);
                if (sensor != null) break;
            }
        }

        public void Handle(SdlSensorEventData sample, ulong timestampUs)
        {
            if (sensor == null || sample.Which != SdlNative.SensorGetInstanceId(sensor)) return;
            // SDL accelerometers report proper acceleration, directed upwards when stationary.
            double seconds = timestampUs != 0 ? timestampUs * 1e-6 : sample.Timestamp * 1e-3;
            filter.Update(new Vec3(-sample.Data[0], -sample.Data[1], -sample.Data[2]), seconds, fused: false);
        }

        public void Stop()
        {
            if (sensor != null)
            {
                SdlNative.SensorClose(sensor);
                sensor = null;
            }
            if (initialized) SdlNative.QuitSubSystem(SdlNative.InitSensor);
            initialized = false;
            filter = default;
        }
    }
}
