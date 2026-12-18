using Slangc.NET;
using System.Text;

namespace WindEngine.Build.Shaders;

internal sealed partial class WindFxResourceCompiler
{
    private sealed class SdlGpuTarget() : NativeTarget("sdlgpu", "spirv", "slang-sdlgpu", "spirv")
    {
        internal override string CacheVersion => "1";
        internal override string CompileProfile => "spirv_1_0";

        // A raw Vulkan module labelled "sdlgpu" would bypass resource remapping.
        internal override bool HandlesCompilation(WindFxTargetDescriptor target) =>
            MatchesBackend(target.Backend) || base.HandlesCompilation(target);

        internal override WindFxTargetDescriptor ComputeTarget(WindFxTargetDescriptor source)
        {
            var target = DefaultDescriptor();
            target.Target = SlangTarget;
            target.MinimumApiVersion = source.MinimumApiVersion;
            target.MaximumApiVersion = source.MaximumApiVersion;
            target.Arguments = source.Arguments;
            return target;
        }

        internal override void Validate(WindFxTargetDescriptor target, WindFxSourceDescriptor descriptor)
        {
            if (!MatchesCompiler(target.Compiler) || !MatchesBackend(target.Backend)
                || !Format.Equals(target.Format, StringComparison.OrdinalIgnoreCase)
                || target.CodeKind != WindFxShaderCodeKind.Binary || !string.IsNullOrWhiteSpace(target.Profile)
                || !string.IsNullOrWhiteSpace(target.Target) || !string.IsNullOrWhiteSpace(target.VertexSource)
                || !string.IsNullOrWhiteSpace(target.FragmentSource))
                throw new InvalidDataException("slang-sdlgpu requires Backend=sdlgpu, Format=spirv, CodeKind=Binary and a shared Slang source.");
        }

        internal override IReadOnlyList<WindFxShaderParameter> Reflect(SlangReflection reflection,
            IReadOnlyList<WindFxSourceParameter> parameters) => ConvertParameters(reflection, parameters);

        internal override WindFxShader[] Compile(WindFxShader shader, WindFxSourceDescriptor descriptor, IReadOnlyList<WindFxShader> pass)
        {
            var mapped = SdlGpuBindings.Remap(shader, descriptor.Parameters) with { Backend = Backend, Format = Format };
            ReadOnlySpan<byte> dxilInput = mapped.Data.Span;
            if (mapped.Stage == WindFxShaderStage.Fragment)
            {
                var vertex = pass.LastOrDefault(s => s.Stage == WindFxShaderStage.Vertex && MatchesBackend(s.Backend) && s.Format == "spirv")
                    ?? throw new InvalidDataException("SDL GPU fragment shaders require a matching vertex stage.");
                dxilInput = SdlGpuLinker.Link(vertex.Data.Span, mapped.Data.Span);
            }
            var converted = SdlShaderCross.Convert(mapped.Data.Span, mapped.EntryPoint, mapped.Stage, dxilInput);
            return
            [
                mapped,
                mapped with { Format = "dxil", Data = converted.Dxil },
                mapped with
                {
                    Format = "msl", CodeKind = WindFxShaderCodeKind.Source,
                    EntryPoint = converted.MetalEntry, Data = converted.Msl
                }
            ];
        }

        internal override void ValidateBinary(ReadOnlySpan<byte> code, WindFxShaderStage stage, string file) =>
            SdlGpuBindings.ValidateSpirv(code, stage);

        internal override void ValidateVariants(WindFxShader[] variants, string path)
        {
            var spirv = variants.FirstOrDefault(s => s.Format == "spirv");
            var dxil = variants.FirstOrDefault(s => s.Format == "dxil");
            var metal = variants.FirstOrDefault(s => s.Format == "msl");
            if (variants.Length != 3 || spirv?.CodeKind != WindFxShaderCodeKind.Binary ||
                dxil?.CodeKind != WindFxShaderCodeKind.Binary || metal?.CodeKind != WindFxShaderCodeKind.Source ||
                dxil.EntryPoint != spirv.EntryPoint ||
                SdlShaderCross.MetalEntry(Encoding.UTF8.GetString(metal.Data.Span), metal.Stage) != metal.EntryPoint)
                throw new InvalidDataException($"Expected an SDL GPU variant set with SPIR-V, DXIL and Metal source in {path}.");
            SdlGpuBindings.ValidateSpirv(spirv.Data.Span, spirv.Stage, spirv.EntryPoint);
            SdlShaderCross.ValidateDxil(dxil.Data.Span, spirv.Stage);
            foreach (var variant in variants)
            {
                if (variant.Stage != spirv.Stage || !MatchesBackend(variant.Backend) ||
                    variant.MinimumApiVersion != spirv.MinimumApiVersion || variant.MaximumApiVersion != spirv.MaximumApiVersion ||
                    !variant.Parameters.SequenceEqual(spirv.Parameters) ||
                    !(variant.ThreadGroupSize ?? []).SequenceEqual(spirv.ThreadGroupSize ?? []))
                    throw new InvalidDataException($"Mismatched SDL GPU resource layouts in {path}.");
            }
        }
    }
}
