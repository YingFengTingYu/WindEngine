using System.Text;
using WindEngine.Build;
using WindEngine.Build.Shaders;

internal static class SdlGpuShaderTests
{
    public static void Compile()
    {
        var directory = Directory.CreateTempSubdirectory("wind-sdlgpu-");
        try
        {
            string descriptor = Path.Combine(directory.FullName, "Probe.windfx.json");
            string source = Path.Combine(directory.FullName, "Probe.slang");
            const string graphics = """
                {
                  "Name":"Probe", "Source":"Probe.slang",
                  "Parameters":[{"Name":"Scale","Type":"Float"},{"Name":"Tint","Type":"Vector3"},{"Name":"Layer","Type":"Texture"}],
                  "Techniques":[{"Name":"Default","Passes":[{"Name":"Draw","VertexEntry":"VS","FragmentEntry":"PS"}]}]
                }
                """;
            File.WriteAllText(descriptor, graphics);
            File.WriteAllText(source, """
                [[vk::binding(7, 0)]] Sampler2D<float4> Layer;
                cbuffer Constants { float Scale; float3 Tint; };
                struct Pixel { float4 position: SV_Position; float2 uv: TEXCOORD0; float4 color: COLOR0; };
                Pixel VS(float2 position: POSITION, float2 uv: TEXCOORD0, float4 color: COLOR0)
                {
                    Pixel v;
                    v.position = float4(position, 0, 1);
                    v.uv = uv;
                    v.color = color;
                    return v;
                }
                float4 PS(Pixel p): SV_Target
                {
                    return Layer.Sample(p.color.xy) * float4(Scale * Tint, 1);
                }
                """);
            byte[] code = RenderEffectCompiler.CompileFile(descriptor, "sdlgpu");
            if (!code.AsSpan().SequenceEqual(RenderEffectCompiler.CompileFile(descriptor, "SDLGPU")))
                throw new Exception("SDL GPU offline compilation is not deterministic.");
            var inputs = new WindFxResourceCompiler.SlangSource(source, File.ReadAllText(source));
            List<string> arguments = ["-lang", "slang", "-entry", "VS", "-stage", "vertex", "-target", "spirv", "-profile", "spirv_1_0"];
            var first = inputs.Compile(arguments);
            var again = inputs.Compile([.. arguments]);
            if (!ReferenceEquals(first.Data, again.Data) || !ReferenceEquals(first.Reflection, again.Reflection) ||
                ReferenceEquals(first.Data, inputs.Compile([.. arguments, "-DPROBE=1"]).Data))
                throw new Exception("Slang compilation was not reused by exact ordered argument list.");
            Reject(() => inputs.Compile([.. arguments, "-Da=1\0-Db=2"]));

            var target = WindFxResourceCompiler.SelectTarget("sdlgpu")!;
            var document = WindFxDocument.Read(code);
            target.ValidateDocument(document, descriptor);
            var shaders = document.Techniques.Single().Passes.Single().Shaders;
            WindFxShader[] fragments = shaders.Where(s => s.Stage == WindFxShaderStage.Fragment).ToArray();
            if (shaders.Count != 6 || fragments.Length != 3 || shaders.Any(s => s.Backend != "sdlgpu") ||
                shaders.Any(s => s.Stage == WindFxShaderStage.Vertex && s.Parameters.Count != 0))
                throw new Exception("Expected three SDL GPU variants per stage with only active resources.");
            var parameters = fragments.Single(s => s.Format == "spirv").Parameters;
            if (parameters.Single(p => p.Name == "Layer").Binding != 7 || parameters.Single(p => p.Name == "Tint").Offset != 16)
                throw new Exception("Lost logical texture slot or std140 padding.");
            var metal = fragments.Single(s => s.Format == "msl");
            var msl = Encoding.UTF8.GetString(metal.Data.Span);
            if (metal.EntryPoint != "main0" || !msl.Contains("[[texture(0)]]") || !msl.Contains("[[buffer(0)]]"))
                throw new Exception("Metal resource indices do not match the dense SDL slots.");

            Reject(() => target.ValidateVariants(fragments[..2], descriptor));
            var vertexDxil = shaders.Single(s => s.Format == "dxil" && s.Stage == WindFxShaderStage.Vertex);
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "dxil" ? s with { Data = vertexDxil.Data } : s).ToArray(), descriptor));
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "dxil" ? s with { Data = s.Data[..^4] } : s).ToArray(), descriptor));
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "msl" ? s : s with { EntryPoint = "wrong" }).ToArray(), descriptor));
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "dxil" ? s with { Data = new byte[16] } : s).ToArray(), descriptor));
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "msl" ? s with { Parameters = [] } : s).ToArray(), descriptor));
            Reject(() => target.ValidateVariants(fragments.Select(s => s.Format == "spirv" ? s with { Data = s.Data[..^1] } : s).ToArray(), descriptor));
            const string rawVulkan = """
                "Targets":[{"Backend":"sdlgpu","Format":"spirv","Target":"spirv","Compiler":"slang","CodeKind":"Binary"}],
                """;
            File.WriteAllText(descriptor, graphics.Insert(graphics.IndexOf('{') + 1, rawVulkan));
            Reject(() => RenderEffectCompiler.CompileFile(descriptor));
            File.WriteAllText(descriptor, graphics.Replace("Vector3", "Vector2"));
            Reject(() => RenderEffectCompiler.CompileFile(descriptor, "sdlgpu"));

            File.WriteAllText(descriptor, """
                {
                  "Name":"Probe", "Source":"Probe.slang",
                  "Techniques":[{"Name":"Default","Passes":[{"Name":"A","ComputeEntry":"writeA"},{"Name":"B","ComputeEntry":"writeB"}]}]
                }
                """);
            File.WriteAllText(source, """
                RWStructuredBuffer<uint> bufferA;
                RWStructuredBuffer<uint> bufferB;
                [shader("compute")] [numthreads(4,2,1)] void writeA(uint3 id: SV_DispatchThreadID) { bufferA[id.x] = id.y; }
                [shader("compute")] [numthreads(1,2,4)] void writeB(uint3 id: SV_DispatchThreadID) { bufferB[id.z] = id.y; }
                """);
            var compute = WindFxDocument.Read(RenderEffectCompiler.CompileFile(descriptor, "sdlgpu"));
            foreach (var pass in compute.Techniques.Single().Passes)
            {
                if (pass.Shaders.Count != 3) throw new Exception("Missing SDL GPU compute variant.");
                foreach (var shader in pass.Shaders)
                {
                    var resource = shader.Parameters.Single();
                    if (resource.Name != "buffer" + pass.Name || resource.Space != 1 || resource.Binding != 0 ||
                        shader.ThreadGroupSize![0] != (pass.Name == "A" ? 4u : 1u))
                        throw new Exception("Resource or workgroup leaked from another compute entry point.");
                }
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("An invalid SDL GPU shader set was accepted.");
    }
}
