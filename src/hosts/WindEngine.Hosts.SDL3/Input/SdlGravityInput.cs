using SDL;
using static SDL.SDL3;
using WindEngine.Input;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Hosts.SDL3.Input
{
    internal unsafe sealed class SdlGravityInput
    {
        private SDL_Sensor* sensor;
        private bool initialized;
        private GravityFilter filter;
        public Vec3? Value => filter.Value;

        public void Start()
        {
            if (initialized || !SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_SENSOR))
            {
                return;
            }

            initialized = true;
            int count;
            SDL_SensorID* devices = SDL_GetSensors(&count);
            if (devices == null)
            {
                return;
            }

            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (SDL_GetSensorTypeForID(devices[i]) != SDL_SensorType.SDL_SENSOR_ACCEL)
                    {
                        continue;
                    }

                    sensor = SDL_OpenSensor(devices[i]);
                    if (sensor != null)
                    {
                        break;
                    }
                }
            }
            finally { SDL_free(devices); }
        }

        public void Handle(SDL_SensorEvent sample)
        {
            if (sensor == null || sample.which != SDL_GetSensorID(sensor))
            {
                return;
            }

            double seconds = (sample.sensor_timestamp != 0 ? sample.sensor_timestamp : sample.timestamp) * 1e-9;
            filter.Update(new Vec3(-sample.data[0], -sample.data[1], -sample.data[2]), seconds, fused: false);
        }

        public void Stop()
        {
            if (sensor != null)
            {
                SDL_CloseSensor(sensor);
                sensor = null;
            }
            if (initialized)
            {
                SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_SENSOR);
            }

            initialized = false;
            filter = default;
        }
    }
}
