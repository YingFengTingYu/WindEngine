using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Input
{
    internal struct GravityFilter
    {
        private double previousTime;
        public Vec3? Value { get; private set; }

        public void Update(Vec3 sample, double seconds, bool fused)
        {
            if (!float.IsFinite(sample.X) || !float.IsFinite(sample.Y) || !float.IsFinite(sample.Z)
                || !double.IsFinite(seconds))
            {
                return;
            }

            if (Value is not Vec3 previous || fused || seconds - previousTime > .5 || seconds < previousTime)
            {
                Value = sample;
            }
            else
            {
                // Keep the low-pass response independent of the device's sampling rate.
                float blend = (float)(1 - Math.Exp(-(seconds - previousTime) / .075));
                Value = Vec3.Lerp(previous, sample, blend);
            }

            previousTime = seconds;
        }

        public static Vec3 Rotate(Vec3 gravity, int quarterTurns) => (quarterTurns & 3) switch
        {
            1 => new(-gravity.Y, gravity.X, gravity.Z),
            2 => new(-gravity.X, -gravity.Y, gravity.Z),
            3 => new(gravity.Y, -gravity.X, gravity.Z),
            _ => gravity
        };
    }
}
