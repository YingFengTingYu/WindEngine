using System.Numerics;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine.Audio.Playback
{
    /// <summary>World-space position (metres), forward/up axes, and velocity (metres per second).</summary>
    public readonly record struct AudioListener(Vec3 Position, Vec3 Forward, Vec3 Up, Vec3 Velocity = default);

    /// <summary>A mono point source. Within ReferenceDistance its gain is one, then falls as inverse distance.</summary>
    public readonly record struct AudioEmitter(Vec3 Position, Vec3 Velocity = default, float ReferenceDistance = 1f);

    internal readonly record struct SpatialMix(float Gain, float Pan, float Rate)
    {
        internal static SpatialMix Calculate(in AudioListener listener, in AudioEmitter emitter)
        {
            if (!Finite(listener.Position) || !Finite(listener.Velocity) || !Finite(emitter.Position)
                || !Finite(emitter.Velocity) || !(emitter.ReferenceDistance > 0) || !float.IsFinite(emitter.ReferenceDistance))
            {
                throw new ArgumentException("Expected finite positions and velocities and a positive reference distance.");
            }

            Vec3 right = Vec3.Normalize(Vec3.Cross(Vec3.Normalize(listener.Forward), Vec3.Normalize(listener.Up)));
            if (!Finite(right))
            {
                throw new ArgumentException("Listener forward and up must form a finite, non-degenerate basis.", nameof(listener));
            }

            Vec3 delta = emitter.Position - listener.Position;
            double distance = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
            if (!double.IsFinite(distance))
            {
                throw new ArgumentException("The separation between listener and emitter must be finite.");
            }
            if (distance == 0) return new SpatialMix(1, 0, 1);
            Vec3 direction = new((float)(delta.X / distance), (float)(delta.Y / distance), (float)(delta.Z / distance));
            const double speedOfSound = 343.0;
            static double Radial(Vec3 velocity, Vec3 axis) =>
                Math.Clamp((double)velocity.X * axis.X + (double)velocity.Y * axis.Y + (double)velocity.Z * axis.Z,
                    -0.95 * speedOfSound, 0.95 * speedOfSound);
            double ratio = (speedOfSound + Radial(listener.Velocity, direction)) / (speedOfSound + Radial(emitter.Velocity, direction));
            return new SpatialMix((float)Math.Min(1, emitter.ReferenceDistance / distance),
                Math.Clamp(Vec3.Dot(direction, right), -1f, 1f), (float)Math.Clamp(ratio, 0.25, 4));
        }

        private static bool Finite(Vec3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
