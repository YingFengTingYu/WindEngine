using System.Buffers.Binary;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    // Filtering a package should preserve every declared tier for the selected API.
    // Without a filter, compatible backends share one program in the WindFX payload.
    private sealed class Direct3DTarget(string backend) : EffectTarget(backend)
    {
        internal override bool MatchesBackend(string name)
            => BackendNames(name).Contains(Backend, StringComparer.OrdinalIgnoreCase);

        internal override void SelectDescriptor(WindFxTargetDescriptor target) => target.Backend = Backend;

        internal override WindFxTargetDescriptor DefaultDescriptor() => new()
        {
            Backend = Backend, Target = "dxbc", Format = "dxbc", CodeKind = WindFxShaderCodeKind.Binary,
            Profile = Backend == "d3d12" ? "sm_5_0" : "sm_4_0"
        };

        internal override void ValidateVariants(WindFxShader[] variants, string path)
        {
            foreach (var shader in variants)
            {
                if (!Compatible(shader))
                    throw new InvalidDataException($"Incompatible {Backend} {shader.Stage} bytecode in {path} ({shader.Profile}).");
            }
        }

        // Inspect the program, including copied binaries that have no profile metadata.
        private bool Compatible(WindFxShader shader)
        {
            ReadOnlySpan<byte> data = shader.Data.Span;
            if (shader.CodeKind != WindFxShaderCodeKind.Binary || data.Length < 32 ||
                !data.StartsWith("DXBC"u8) || Read(data, 24) != data.Length) return false;
            uint count = Read(data, 28);
            if (count > (data.Length - 32) / 4) return false;
            uint model = 0;
            bool downlevel = false;
            for (int index = 0; index < count; index++)
            {
                uint offset = Read(data, 32 + index * 4);
                if ((offset & 3) != 0 || offset < 32 + count * 4 || offset > data.Length - 8) return false;
                var part = data[(int)offset..];
                uint size = Read(part, 4);
                if (size > part.Length - 8) return false;
                if (part.StartsWith("Aon9"u8)) downlevel = true;
                bool dxil = part.StartsWith("DXIL"u8);
                if (!dxil && !part.StartsWith("SHDR"u8) && !part.StartsWith("SHEX"u8)) continue;
                if (model != 0 || size < 8 || (size & 3) != 0 || Read(part, 12) != size / 4 ||
                    !shader.Format.Equals(dxil ? "dxil" : "dxbc", StringComparison.OrdinalIgnoreCase) ||
                    dxil && (size < 24 || !part[16..].StartsWith("DXIL"u8))) return false;
                uint version = Read(part, 8);
                uint stage = shader.Stage switch { WindFxShaderStage.Vertex => 1u, WindFxShaderStage.Fragment => 0u, _ => 5u };
                if (version >> 16 != stage) return false;
                model = version & 0xff;
                if (dxil != (model >= 0x60)) return false;
            }

            bool compute = shader.Stage == WindFxShaderStage.Compute;
            bool allowed = Backend switch
            {
                "d3d10" => !compute && model is 0x40 or 0x41,
                "d3d11" => model == 0x50 || !compute && model is 0x40 or 0x41,
                _ => model is >= 0x60 and <= 0x69 || !compute && model is 0x50 or 0x51
            };
            if (!allowed) return false;
            if (string.IsNullOrEmpty(shader.Profile)) return !downlevel;
            string prefix = shader.Stage switch { WindFxShaderStage.Vertex => "vs_", WindFxShaderStage.Fragment => "ps_", _ => "cs_" };
            string profile = shader.Profile.ToLowerInvariant();
            if (!profile.StartsWith("sm_", StringComparison.Ordinal) && !profile.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            if (downlevel) return model == 0x40 && profile[3..] is "4_0_level_9_1" or "4_0_level_9_3";
            return profile[3..] == $"{model >> 4}_{model & 15}";
        }

        private static uint Read(ReadOnlySpan<byte> data, int offset)
            => BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
    }

    private static string[] BackendNames(string name) => name.Split([',', ';', '|'],
        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
