using System.Numerics;

namespace WindEngine.Particles.Cocos
{
    public enum ParticleEmitterMode { Gravity, Radius }
    public enum ParticlePositionType { Free, Relative, Grouped }

    /// <summary>Immutable Cocos parameters. Coordinates are Y-up, angles are degrees and time is seconds.</summary>
    public sealed record ParticleDefinition
    {
        public int MaxParticles { get; init; } = 1;
        public float Duration { get; init; } = -1;
        public float Life { get; init; } = 1;
        public float LifeVariance { get; init; } = 0;
        public float Angle { get; init; } = 0;
        public float AngleVariance { get; init; } = 0;
        public System.Numerics.Vector2 Position { get; init; } = default;
        public System.Numerics.Vector2 PositionVariance { get; init; } = default;
        public Vector4 StartColor { get; init; } = Vector4.One;
        public Vector4 StartColorVariance { get; init; } = default;
        public Vector4 EndColor { get; init; } = Vector4.One;
        public Vector4 EndColorVariance { get; init; } = default;
        public float StartSize { get; init; } = 1;
        public float StartSizeVariance { get; init; } = 0;
        public float EndSize { get; init; } = -1;
        public float EndSizeVariance { get; init; } = 0;
        public float StartSpin { get; init; } = 0;
        public float StartSpinVariance { get; init; } = 0;
        public float EndSpin { get; init; } = 0;
        public float EndSpinVariance { get; init; } = 0;
        public ParticleEmitterMode EmitterMode { get; init; } = ParticleEmitterMode.Gravity;
        public System.Numerics.Vector2 Gravity { get; init; } = default;
        public float Speed { get; init; } = 0;
        public float SpeedVariance { get; init; } = 0;
        public float RadialAcceleration { get; init; } = 0;
        public float RadialAccelerationVariance { get; init; } = 0;
        public float TangentialAcceleration { get; init; } = 0;
        public float TangentialAccelerationVariance { get; init; } = 0;
        public bool RotationIsDirection { get; init; } = false;
        public float StartRadius { get; init; } = 0;
        public float StartRadiusVariance { get; init; } = 0;
        public float EndRadius { get; init; } = 0;
        public float EndRadiusVariance { get; init; } = 0;
        public float RotatePerSecond { get; init; } = 0;
        public float RotatePerSecondVariance { get; init; } = 0;
        public int YCoordFlipped { get; init; } = 1;
        public int BlendSource { get; init; } = 1;
        public int BlendDestination { get; init; } = 771;

        // Cocos 3.6 intentionally ignores the plist emissionRate field.
        public float EmissionRate => MaxParticles / Life;

        public void Validate()
        {
            if (MaxParticles < 1 || MaxParticles > 1_000_000 || Life <= 0 ||
                (Duration < 0 && Duration != -1) || !PortableLibraryCompat.IsEnumDefined(EmitterMode) ||
                YCoordFlipped is not (1 or -1))
            {
                throw new InvalidDataException("Invalid particle capacity, life, duration, mode or coordinate direction.");
            }
            foreach (float value in new float[] {
MaxParticles, Duration, Life, LifeVariance, Angle, AngleVariance, Position.X, Position.Y, PositionVariance.X, PositionVariance.Y, StartColor.X, StartColor.Y, StartColor.Z, StartColor.W, StartColorVariance.X, StartColorVariance.Y, StartColorVariance.Z, StartColorVariance.W, EndColor.X, EndColor.Y, EndColor.Z, EndColor.W, EndColorVariance.X, EndColorVariance.Y, EndColorVariance.Z, EndColorVariance.W, StartSize, StartSizeVariance, EndSize, EndSizeVariance, StartSpin, StartSpinVariance, EndSpin, EndSpinVariance, Gravity.X, Gravity.Y, Speed, SpeedVariance, RadialAcceleration, RadialAccelerationVariance, TangentialAcceleration, TangentialAccelerationVariance, StartRadius, StartRadiusVariance, EndRadius, EndRadiusVariance, RotatePerSecond, RotatePerSecondVariance, YCoordFlipped, BlendSource, BlendDestination
            })
            {
                if (!float.IsFinite(value)) { throw new InvalidDataException("Particle parameters must be finite."); }
            }
            if (!float.IsFinite(EmissionRate) || EmissionRate <= 0)
            {
                throw new InvalidDataException("Particle emission rate must be finite and positive.");
            }
            if ((BlendSource, BlendDestination) is not ((1, 771) or (770, 771) or (770, 1) or (770, 772)))
            {
                throw new NotSupportedException($"Unsupported Cocos blend factors: {BlendSource}, {BlendDestination}.");
            }
        }
    }
}
