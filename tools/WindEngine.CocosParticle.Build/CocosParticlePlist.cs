using WindEngine.Graphics.Drawing;
using System.Globalization;
using System.Numerics;
using System.Xml;
using System.Xml.Linq;
using WindEngine.CocosParticle;

namespace WindEngine.Build
{
    public sealed record CocosParticleImport(ParticleDefinition Definition, string TextureFileName, string TextureImageData);

    /// <summary>Reads XML Particle Designer/Cocos plists, including real values stored as integer elements.</summary>
    public static class CocosParticlePlist
    {
        public static CocosParticleImport Read(Stream input)
        {
            using XmlReader reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = 16 * 1024 * 1024
            });
            XElement root = XDocument.Load(reader).Root;
            if (root?.Name != "plist" || root.Element("dict") is not XElement dictionary)
            {
                throw new InvalidDataException("Expected an XML plist dictionary.");
            }
            XElement[] nodes = dictionary.Elements().ToArray();
            if (nodes.Length % 2 != 0) { throw new InvalidDataException("Incomplete plist dictionary."); }
            Dictionary<string, XElement> values = new(StringComparer.Ordinal);
            for (int index = 0; index < nodes.Length; index += 2)
            {
                if (nodes[index].Name != "key")
                {
                    throw new InvalidDataException("Invalid plist key.");
                }
                // Cocos assigns into its ValueMap: the final duplicate wins (the original 1.plist relies on this).
                values[nodes[index].Value] = nodes[index + 1];
            }
            string Text(string key) => values.TryGetValue(key, out XElement value) ? value.Value : "";
            float Number(string key, float fallback = 0)
            {
                if (!values.TryGetValue(key, out XElement value)) { return fallback; }
                if (value.Name == "true") { return 1; }
                if (value.Name == "false") { return 0; }
                if (value.Name.LocalName is not ("real" or "integer" or "string") ||
                    !float.TryParse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) || !float.IsFinite(result))
                {
                    throw new InvalidDataException($"Invalid particle number '{key}'.");
                }
                return result;
            }
            int Integer(string key, int fallback = 0)
            {
                float value = Number(key, fallback);
                if (value != MathF.Truncate(value) || value < int.MinValue || value >= 2147483648f)
                {
                    throw new InvalidDataException($"Invalid particle integer '{key}'.");
                }
                return (int)value;
            }
            System.Numerics.Vector2 Point(string key) => new(Number(key + "x"), Number(key + "y"));
            Vector4 Color(string key) => new(Number(key + "Red"), Number(key + "Green"), Number(key + "Blue"), Number(key + "Alpha"));
            // Particle Designer 2's configName triggers integer conversion for these three radius fields in Cocos 3.6.
            float RadiusNumber(string key) => Text("configName").Length > 0 ? MathF.Truncate(Number(key)) : Number(key);
            ParticleDefinition definition = new()
            {
                MaxParticles = Integer("maxParticles"),
                Duration = Number("duration"),
                Life = Number("particleLifespan"),
                LifeVariance = Number("particleLifespanVariance"),
                Angle = Number("angle"),
                AngleVariance = Number("angleVariance"),
                Position = Point("sourcePosition"),
                PositionVariance = Point("sourcePositionVariance"),
                StartColor = Color("startColor"),
                StartColorVariance = Color("startColorVariance"),
                EndColor = Color("finishColor"),
                EndColorVariance = Color("finishColorVariance"),
                StartSize = Number("startParticleSize"),
                StartSizeVariance = Number("startParticleSizeVariance"),
                EndSize = Number("finishParticleSize"),
                EndSizeVariance = Number("finishParticleSizeVariance"),
                StartSpin = Number("rotationStart"),
                StartSpinVariance = Number("rotationStartVariance"),
                EndSpin = Number("rotationEnd"),
                EndSpinVariance = Number("rotationEndVariance"),
                EmitterMode = (ParticleEmitterMode)Integer("emitterType"),
                Gravity = Point("gravity"),
                Speed = Number("speed"),
                SpeedVariance = Number("speedVariance"),
                RadialAcceleration = Number("radialAcceleration"),
                RadialAccelerationVariance = Number("radialAccelVariance"),
                TangentialAcceleration = Number("tangentialAcceleration"),
                TangentialAccelerationVariance = Number("tangentialAccelVariance"),
                RotationIsDirection = Number("rotationIsDir") != 0,
                StartRadius = RadiusNumber("maxRadius"),
                StartRadiusVariance = Number("maxRadiusVariance"),
                EndRadius = RadiusNumber("minRadius"),
                EndRadiusVariance = Number("minRadiusVariance"),
                RotatePerSecond = RadiusNumber("rotatePerSecond"),
                RotatePerSecondVariance = Number("rotatePerSecondVariance"),
                YCoordFlipped = Integer("yCoordFlipped", 1),
                BlendSource = Integer("blendFuncSource"),
                BlendDestination = Integer("blendFuncDestination"),
            };
            definition.Validate();
            return new(definition, Text("textureFileName"), Text("textureImageData"));
        }
    }
}
