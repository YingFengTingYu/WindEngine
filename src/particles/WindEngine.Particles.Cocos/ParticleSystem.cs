using WindEngine.Graphics.Drawing;
// Algorithm ported from Cocos2d-x 3.6 CCParticleSystem.cpp.
// Copyright (c) 2008-2010 Ricardo Quesada; 2010-2012 cocos2d-x.org;
// 2011 Zynga Inc.; 2013-2014 Chukong Technologies Inc. See licenses/Cocos2d-x.
using System.Numerics;

namespace WindEngine.Particles.Cocos
{
    public readonly record struct ParticleSnapshot(System.Numerics.Vector2 Position, Vector4 Color, float Size, float Rotation, float TimeToLive);

    /// <summary>CPU simulation with fixed capacity. Update and draw on the owning application's thread.</summary>
    public sealed class ParticleSystem
    {
        private struct Particle
        {
            public System.Numerics.Vector2 Position, StartPosition, Velocity;
            public Vector4 Color, DeltaColor;
            public float TimeToLive, Size, DeltaSize, Rotation, DeltaRotation;
            public float RadialAcceleration, TangentialAcceleration, Radius, DeltaRadius, Angle, AngularVelocity;
        }

        private readonly Particle[] particles;
        private uint randomState;
        private float emitCounter;
        private float emissionRate;
        private Matrix3x2 localTransform = Matrix3x2.Identity;
        private ParticlePositionType positionType;

        public ParticleSystem(ParticleDefinition definition, uint seed = 1)
        {
            PortableLibraryCompat.ThrowIfNull(definition);
            definition.Validate();
            Definition = definition;
            particles = new Particle[definition.MaxParticles];
            randomState = seed == 0 ? 1 : seed;
            Position = definition.Position;
            emissionRate = definition.EmissionRate;
        }

        public ParticleDefinition Definition { get; }
        public int Count { get; private set; }
        public bool IsActive { get; private set; } = true;
        public bool IsFinished => !IsActive && Count == 0;
        public float Elapsed { get; private set; }
        public Matrix3x2 LocalTransform { get => localTransform; set => localTransform = value; }
        public Matrix3x2 ParentTransform { get; set; } = Matrix3x2.Identity;
        public Matrix3x2 WorldTransform => localTransform * ParentTransform;
        public System.Numerics.Vector2 Position { get => localTransform.Translation; set => localTransform.Translation = value; }
        public ParticlePositionType PositionType
        {
            get => positionType;
            set
            {
                if (!PortableLibraryCompat.IsEnumDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
                if (Count != 0 && value != positionType) { throw new InvalidOperationException("Change position type before emitting, or reset first."); }
                positionType = value;
            }
        }
        public float EmissionRate
        {
            get => emissionRate;
            set
            {
                if (!float.IsFinite(value) || value < 0) { throw new ArgumentOutOfRangeException(nameof(value)); }
                emissionRate = value;
            }
        }

        public void Stop()
        {
            IsActive = false;
            Elapsed = Definition.Duration;
            emitCounter = 0;
        }

        /// <summary>Clear live particles and restart emission. An explicit seed also restarts the random sequence.</summary>
        public void Reset(uint? seed = null)
        {
            Count = 0;
            Elapsed = 0;
            emitCounter = 0;
            IsActive = true;
            if (seed.HasValue) { randomState = seed.Value == 0 ? 1 : seed.Value; }
        }

        public bool AddParticle()
        {
            if (Count == particles.Length) { return false; }
            ParticleDefinition d = Definition;
            Particle p = new();
            p.TimeToLive = MathF.Max(0, Vary(d.Life, d.LifeVariance));
            // Zero-lived particles are removed on update; avoid infinity/NaN in their deltas.
            float inverseLife = p.TimeToLive > 0 ? 1 / p.TimeToLive : 0;
            p.Position = new(d.PositionVariance.X * RandomSigned(), d.PositionVariance.Y * RandomSigned());
            p.Color = VaryColor(d.StartColor, d.StartColorVariance);
            p.DeltaColor = (VaryColor(d.EndColor, d.EndColorVariance) - p.Color) * inverseLife;
            p.Size = MathF.Max(0, Vary(d.StartSize, d.StartSizeVariance));
            p.DeltaSize = d.EndSize == -1 ? 0 : (MathF.Max(0, Vary(d.EndSize, d.EndSizeVariance)) - p.Size) * inverseLife;
            p.Rotation = Vary(d.StartSpin, d.StartSpinVariance);
            p.DeltaRotation = (Vary(d.EndSpin, d.EndSpinVariance) - p.Rotation) * inverseLife;
            p.StartPosition = PositionType == ParticlePositionType.Free ? WorldTransform.Translation : Position;
            float angle = DegreesToRadians(Vary(d.Angle, d.AngleVariance));
            if (d.EmitterMode == ParticleEmitterMode.Gravity)
            {
                p.Velocity = new System.Numerics.Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Vary(d.Speed, d.SpeedVariance);
                p.RadialAcceleration = Vary(d.RadialAcceleration, d.RadialAccelerationVariance);
                p.TangentialAcceleration = Vary(d.TangentialAcceleration, d.TangentialAccelerationVariance);
                if (d.RotationIsDirection) { p.Rotation = -MathF.Atan2(p.Velocity.Y, p.Velocity.X) * (180 / MathF.PI); }
            }
            else
            {
                p.Radius = Vary(d.StartRadius, d.StartRadiusVariance);
                float endRadius = Vary(d.EndRadius, d.EndRadiusVariance);
                p.DeltaRadius = d.EndRadius == -1 ? 0 : (endRadius - p.Radius) * inverseLife;
                p.Angle = angle;
                p.AngularVelocity = DegreesToRadians(Vary(d.RotatePerSecond, d.RotatePerSecondVariance));
            }
            particles[Count++] = p;
            return true;
        }

        public void Update(float seconds)
        {
            if (!float.IsFinite(seconds) || seconds < 0) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
            if (IsActive && emissionRate > 0)
            {
                float interval = 1 / emissionRate;
                if (Count < particles.Length) { emitCounter += seconds; }
                // Strict >, emission-before-aging and duration-after-emission match Cocos 3.6.
                while (Count < particles.Length && emitCounter > interval)
                {
                    AddParticle();
                    emitCounter -= interval;
                }
                Elapsed += seconds;
                if (Definition.Duration != -1 && Definition.Duration < Elapsed) { Stop(); }
            }
            int index = 0;
            while (index < Count)
            {
                ref Particle p = ref particles[index];
                p.TimeToLive -= seconds;
                if (p.TimeToLive <= 0)
                {
                    particles[index] = particles[--Count];
                    continue;
                }
                if (Definition.EmitterMode == ParticleEmitterMode.Gravity)
                {
                    System.Numerics.Vector2 radial = p.Position == System.Numerics.Vector2.Zero ? System.Numerics.Vector2.Zero : System.Numerics.Vector2.Normalize(p.Position);
                    System.Numerics.Vector2 tangent = new(-radial.Y, radial.X);
                    p.Velocity += (Definition.Gravity + radial * p.RadialAcceleration + tangent * p.TangentialAcceleration) * seconds;
                    // The upstream flag multiplies BOTH components in gravity mode.
                    p.Position += p.Velocity * (seconds * Definition.YCoordFlipped);
                }
                else
                {
                    p.Angle += p.AngularVelocity * seconds;
                    p.Radius += p.DeltaRadius * seconds;
                    p.Position = new(-MathF.Cos(p.Angle) * p.Radius, -MathF.Sin(p.Angle) * p.Radius * Definition.YCoordFlipped);
                }
                p.Color += p.DeltaColor * seconds;
                p.Size = MathF.Max(0, p.Size + p.DeltaSize * seconds);
                p.Rotation += p.DeltaRotation * seconds;
                index++;
            }
        }

        /// <summary>Current center in Cocos world coordinates; scale/rotation of quads follows WorldTransform.</summary>
        public ParticleSnapshot GetParticle(int index)
        {
            if ((uint)index >= (uint)Count) { throw new ArgumentOutOfRangeException(nameof(index)); }
            ref Particle p = ref particles[index];
            Matrix3x2 world = WorldTransform;
            System.Numerics.Vector2 position = PositionType switch
            {
                ParticlePositionType.Free => System.Numerics.Vector2.TransformNormal(p.Position, world) + p.StartPosition,
                ParticlePositionType.Relative => System.Numerics.Vector2.Transform(p.Position - Position + p.StartPosition, world),
                _ => System.Numerics.Vector2.Transform(p.Position, world)
            };
            return new(position, p.Color, p.Size, p.Rotation, p.TimeToLive);
        }

        private float RandomSigned()
        {
            // Explicit 32-bit generator, independent of runtime version and pointer size.
            uint value = randomState;
            value ^= value << 13; value ^= value >> 17; value ^= value << 5;
            randomState = value;
            return (value >> 8) * (2f / 16777216f) - 1;
        }
        private float Vary(float value, float variance) => value + variance * RandomSigned();
        private Vector4 VaryColor(Vector4 value, Vector4 variance) => Vector4.Clamp(new(
            Vary(value.X, variance.X), Vary(value.Y, variance.Y), Vary(value.Z, variance.Z), Vary(value.W, variance.W)), Vector4.Zero, Vector4.One);
        private static float DegreesToRadians(float degrees) => degrees * (MathF.PI / 180);
    }
}
