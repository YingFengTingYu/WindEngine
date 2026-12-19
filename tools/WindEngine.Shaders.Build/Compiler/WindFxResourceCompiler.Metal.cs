using System.Text;
using WindEngine.Graphics.Metal;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    private sealed class MetalTarget() : EffectTarget("metal")
    {
        internal override WindFxTargetDescriptor DefaultDescriptor() => new()
        {
            Backend = Backend, Format = "msl", Target = "metal", CompileProfile = "-",
            CodeKind = WindFxShaderCodeKind.Source
        };

        internal override void ValidateVariants(WindFxShader[] variants, string path)
        {
            foreach (var shader in variants)
                if (!shader.Format.Equals("msl", StringComparison.OrdinalIgnoreCase) ||
                    shader.CodeKind != WindFxShaderCodeKind.Source || shader.Data.IsEmpty ||
                    shader.MaximumApiVersion != 0 && shader.MaximumApiVersion < shader.MinimumApiVersion)
                    throw new InvalidDataException($"Invalid Metal {shader.Stage} variant in {path}.");
        }
    }

    // Slang emits the [[stage]] syntax even when no MSL profile is supplied. Keep the original
    // source for newer compilers. Intersect both ranges with the author's limits, including compute.
    internal static IEnumerable<WindFxShader> MetalVariants(WindFxShader shader)
    {
        uint floor = Math.Max(shader.MinimumApiVersion, shader.Stage == WindFxShaderStage.Compute ? 200u : 100u);
        uint ceiling = shader.MaximumApiVersion == 0 ? uint.MaxValue : shader.MaximumApiVersion;
        if (floor > ceiling) throw new InvalidDataException("Empty Metal shader version range.");
        if (floor < 230)
        {
            string source = Encoding.UTF8.GetString(shader.Data.Span);
            yield return shader with
            {
                Profile = $"metal_{floor / 100}_{floor % 100 / 10}",
                MinimumApiVersion = floor, MaximumApiVersion = Math.Min(ceiling, 229),
                Data = Encoding.UTF8.GetBytes(MetalShaderSource.Legacy(source))
            };
        }
        if (ceiling >= 230)
            yield return shader with { MinimumApiVersion = Math.Max(floor, 230u) };
    }
}
