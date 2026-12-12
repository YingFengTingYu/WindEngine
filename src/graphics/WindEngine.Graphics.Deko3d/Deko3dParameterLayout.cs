using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Deko3d
{
    internal sealed class Deko3dParameterLayout
    {
        private readonly Copy[] copies;
        private readonly bool useSnapshotLayout;
        public Deko3dParameterLayout(IReadOnlyList<WindFxParameter> definitions, WindFxShader vertex, WindFxShader fragment)
        {
            Dictionary<string, (int Offset, WindFxParameterType Type, int Count)> sources = new(StringComparer.Ordinal);
            int sourceOffset = 0;
            foreach (WindFxParameter definition in definitions)
            {
                int count = ComponentCount(definition.Type);
                if (count == 0)
                {
                    continue;
                }

                if (count > 4 || (sourceOffset & 3) + count > 4)
                {
                    sourceOffset = (sourceOffset + 3) & ~3;
                }

                sources.Add(definition.Name, (sourceOffset, definition.Type, count));
                sourceOffset += count;
            }

            if (sourceOffset > RenderEffectParameterSnapshot.Capacity)
            {
                throw new InvalidDataException("deko3d parameter snapshot exceeds 256 bytes.");
            }

            Dictionary<string, Copy> bindings = new(StringComparer.Ordinal);
            int[] owners = Enumerable.Repeat(-1, RenderEffectParameterSnapshot.Capacity).ToArray();
            foreach (WindFxShader shader in new[]
            {
                vertex,
                fragment
            }

            )
            {
                foreach (WindFxShaderParameter parameter in shader.Parameters)
                {
                    if (parameter.Type is WindFxParameterType.Texture or WindFxParameterType.Sampler)
                    {
                        if (parameter.Binding != 0 || parameter.Space != 0)
                        {
                            throw new InvalidDataException("deko3d only binds the source texture at slot 0.");
                        }

                        continue;
                    }

                    if (!sources.TryGetValue(parameter.Name, out (int Offset, WindFxParameterType Type, int Count) source) || parameter.Type != source.Type || parameter.Binding != 1 || parameter.Space != 0 || parameter.Offset < 0 || parameter.Offset % sizeof(float) != 0 || parameter.Size != source.Count * sizeof(float) || parameter.Offset > 256 - parameter.Size)
                    {
                        throw new InvalidDataException($"Invalid deko3d parameter layout: {parameter.Name}.");
                    }

                    Copy copy = new(source.Offset, parameter.Offset / sizeof(float), source.Count, source.Type == WindFxParameterType.Int);
                    if (bindings.TryGetValue(parameter.Name, out Copy previous))
                    {
                        if (previous != copy)
                        {
                            throw new InvalidDataException($"deko3d shader stages disagree on parameter {parameter.Name}.");
                        }

                        continue;
                    }

                    for (int i = 0; i < copy.Count; i++)
                    {
                        if (owners[copy.Destination + i] != -1)
                        {
                            throw new InvalidDataException($"Overlapping deko3d parameter: {parameter.Name}.");
                        }

                        owners[copy.Destination + i] = copy.Source;
                    }

                    bindings.Add(parameter.Name, copy);
                }
            }

            this.copies = bindings.Values.ToArray();
            // Explicitly copied DKSH modules can use the documented snapshot layout without reflection.
            this.useSnapshotLayout = vertex.Parameters.Count == 0 && fragment.Parameters.Count == 0;
        }

        public RenderEffectParameterSnapshot Apply(in RenderEffectParameterSnapshot snapshot)
        {
            if (this.useSnapshotLayout)
            {
                return snapshot;
            }

            RenderEffectParameterSnapshot result = default;
            foreach (Copy copy in this.copies)
            {
                for (int i = 0; i < copy.Count; i++)
                {
                    result[copy.Destination + i] = copy.Integer ? BitConverter.Int32BitsToSingle((int)snapshot[copy.Source + i]) : snapshot[copy.Source + i];
                }
            }

            return result;
        }

        private static int ComponentCount(WindFxParameterType type) => type switch
        {
            WindFxParameterType.Float or WindFxParameterType.Int => 1,
            WindFxParameterType.Vector2 => 2,
            WindFxParameterType.Vector3 => 3,
            WindFxParameterType.Vector4 => 4,
            WindFxParameterType.Matrix4x4 => 16,
            _ => 0
        };
        private readonly record struct Copy(int Source, int Destination, int Count, bool Integer);
    }
}
