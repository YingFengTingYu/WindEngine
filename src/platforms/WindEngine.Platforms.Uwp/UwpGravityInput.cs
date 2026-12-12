using WindEngine.Input;
using WindEngine.App;
using System.Runtime.InteropServices;
using Windows.Devices.Sensors;
using Windows.Graphics.Display;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Platforms.Uwp;

internal sealed class UwpGravityInput(DisplayInformation display)
{
    private Accelerometer? sensor;
    private bool active;
    private bool attempted;
    private DisplayOrientations orientation;
    private GravityFilter filter;

    internal void SetActive(bool value)
    {
        active = value;
        if (active) return;
        sensor = null;
        attempted = false;
        filter = default;
        orientation = DisplayOrientations.None;
    }

    internal Vec3? Read()
    {
        if (!active) return null;
        try
        {
            if (!attempted)
            {
                attempted = true;
                sensor = Accelerometer.GetDefault();
            }
            if (sensor == null) return null;

            var currentOrientation = display.CurrentOrientation;
            if (orientation != currentOrientation)
            {
                sensor.ReadingTransform = currentOrientation;
                orientation = currentOrientation;
                filter = default;
            }

            var reading = sensor.GetCurrentReading();
            if (reading == null) return null;
            var sample = new Vec3((float)reading.AccelerationX, (float)reading.AccelerationY, (float)reading.AccelerationZ);
            filter.Update(sample * InputDispatcher.StandardGravity, reading.Timestamp.Ticks / (double)TimeSpan.TicksPerSecond, fused: false);
            return filter.Value;
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
