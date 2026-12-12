using System.Numerics;
using System.Text;

namespace WindEngine.Particles.Cocos
{
    /// <summary>Versioned, reflection-free build/runtime format; no XML parser is needed at runtime.</summary>
    public static class ParticleDefinitionBinary
    {
        public static byte[] Write(ParticleDefinition definition)
        {
            definition.Validate();
            using MemoryStream output = new();
            using BinaryWriter writer = new(output, Encoding.UTF8, true);
            writer.Write(0x31504357); // WCP1
            writer.Write(definition.MaxParticles);
            writer.Write(definition.Duration);
            writer.Write(definition.Life);
            writer.Write(definition.LifeVariance);
            writer.Write(definition.Angle);
            writer.Write(definition.AngleVariance);
            writer.Write(definition.Position.X); writer.Write(definition.Position.Y);
            writer.Write(definition.PositionVariance.X); writer.Write(definition.PositionVariance.Y);
            writer.Write(definition.StartColor.X); writer.Write(definition.StartColor.Y); writer.Write(definition.StartColor.Z); writer.Write(definition.StartColor.W);
            writer.Write(definition.StartColorVariance.X); writer.Write(definition.StartColorVariance.Y); writer.Write(definition.StartColorVariance.Z); writer.Write(definition.StartColorVariance.W);
            writer.Write(definition.EndColor.X); writer.Write(definition.EndColor.Y); writer.Write(definition.EndColor.Z); writer.Write(definition.EndColor.W);
            writer.Write(definition.EndColorVariance.X); writer.Write(definition.EndColorVariance.Y); writer.Write(definition.EndColorVariance.Z); writer.Write(definition.EndColorVariance.W);
            writer.Write(definition.StartSize);
            writer.Write(definition.StartSizeVariance);
            writer.Write(definition.EndSize);
            writer.Write(definition.EndSizeVariance);
            writer.Write(definition.StartSpin);
            writer.Write(definition.StartSpinVariance);
            writer.Write(definition.EndSpin);
            writer.Write(definition.EndSpinVariance);
            writer.Write((int)definition.EmitterMode);
            writer.Write(definition.Gravity.X); writer.Write(definition.Gravity.Y);
            writer.Write(definition.Speed);
            writer.Write(definition.SpeedVariance);
            writer.Write(definition.RadialAcceleration);
            writer.Write(definition.RadialAccelerationVariance);
            writer.Write(definition.TangentialAcceleration);
            writer.Write(definition.TangentialAccelerationVariance);
            writer.Write(definition.RotationIsDirection);
            writer.Write(definition.StartRadius);
            writer.Write(definition.StartRadiusVariance);
            writer.Write(definition.EndRadius);
            writer.Write(definition.EndRadiusVariance);
            writer.Write(definition.RotatePerSecond);
            writer.Write(definition.RotatePerSecondVariance);
            writer.Write(definition.YCoordFlipped);
            writer.Write(definition.BlendSource);
            writer.Write(definition.BlendDestination);
            return output.ToArray();
        }

        public static ParticleDefinition Read(Stream input)
        {
            using BinaryReader reader = new(input, Encoding.UTF8, true);
            if (reader.ReadInt32() != 0x31504357) { throw new InvalidDataException("Unsupported Cocos particle definition."); }
            ParticleDefinition definition = new()
            {
                MaxParticles = reader.ReadInt32(),
                Duration = reader.ReadSingle(),
                Life = reader.ReadSingle(),
                LifeVariance = reader.ReadSingle(),
                Angle = reader.ReadSingle(),
                AngleVariance = reader.ReadSingle(),
                Position = new(reader.ReadSingle(), reader.ReadSingle()),
                PositionVariance = new(reader.ReadSingle(), reader.ReadSingle()),
                StartColor = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                StartColorVariance = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                EndColor = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                EndColorVariance = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                StartSize = reader.ReadSingle(),
                StartSizeVariance = reader.ReadSingle(),
                EndSize = reader.ReadSingle(),
                EndSizeVariance = reader.ReadSingle(),
                StartSpin = reader.ReadSingle(),
                StartSpinVariance = reader.ReadSingle(),
                EndSpin = reader.ReadSingle(),
                EndSpinVariance = reader.ReadSingle(),
                EmitterMode = (ParticleEmitterMode)reader.ReadInt32(),
                Gravity = new(reader.ReadSingle(), reader.ReadSingle()),
                Speed = reader.ReadSingle(),
                SpeedVariance = reader.ReadSingle(),
                RadialAcceleration = reader.ReadSingle(),
                RadialAccelerationVariance = reader.ReadSingle(),
                TangentialAcceleration = reader.ReadSingle(),
                TangentialAccelerationVariance = reader.ReadSingle(),
                RotationIsDirection = reader.ReadBoolean(),
                StartRadius = reader.ReadSingle(),
                StartRadiusVariance = reader.ReadSingle(),
                EndRadius = reader.ReadSingle(),
                EndRadiusVariance = reader.ReadSingle(),
                RotatePerSecond = reader.ReadSingle(),
                RotatePerSecondVariance = reader.ReadSingle(),
                YCoordFlipped = reader.ReadInt32(),
                BlendSource = reader.ReadInt32(),
                BlendDestination = reader.ReadInt32(),
            };
            if (input.ReadByte() != -1) { throw new InvalidDataException("Trailing data in Cocos particle definition."); }
            definition.Validate();
            return definition;
        }
    }
}
