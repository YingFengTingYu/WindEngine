using System.Text;
using WindEngine.Build;
using WindEngine.Build.Shaders;

internal static class MetalShaderTests
{
    internal static void Compile() => Compile(null);

    internal static void Compile(string outputDirectory)
    {
        const string fragment = """
            struct KernelContext_0 { texture2d<float> color; sampler state; };
            [[fragment]] float4 PS() {
                thread KernelContext_0 kernelContext_0;
                (&kernelContext_0)->color = color_0;
                (&kernelContext_0)->state = state_0;
                return float4(0);
            }
            """;
        var template = new WindFxShader
        {
            Backend = "metal", Format = "msl", CodeKind = WindFxShaderCodeKind.Source,
            Stage = WindFxShaderStage.Fragment, Data = Encoding.UTF8.GetBytes(fragment)
        };
        var pair = WindFxResourceCompiler.MetalVariants(template).ToArray();
        if (pair.Length != 2) throw new Exception("Expected two graphics variants.");
        var old = Encoding.UTF8.GetString(pair[0].Data.Span);
        if (pair[0].MinimumApiVersion != 100 || pair[0].MaximumApiVersion != 229 ||
            pair[1].MinimumApiVersion != 230 || pair[1].MaximumApiVersion != 0 ||
            !old.Contains("fragment float4 PS") || !old.Contains("= { color_0, state_0 };") ||
            !pair[1].Data.Span.SequenceEqual(template.Data.Span))
            throw new Exception("Incorrect MSL variants.");
        var limited = WindFxResourceCompiler.MetalVariants(template with { MinimumApiVersion = 120, MaximumApiVersion = 210 }).Single();
        if (limited.MinimumApiVersion != 120 || limited.MaximumApiVersion != 210 ||
            WindFxResourceCompiler.MetalVariants(template with { MinimumApiVersion = 310 }).Single().MinimumApiVersion != 310 ||
            WindFxResourceCompiler.MetalVariants(template with { Stage = WindFxShaderStage.Compute }).First().MinimumApiVersion != 200)
            throw new Exception("Metal shader tiers ignored a version constraint.");

        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows()) return;
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        foreach (var file in new[] { "tests/RenderEffectBlend/TwoTargets", "tests/RenderEffectBlend/Compute",
            "src/animation/WindEngine.Animation.Spine/Shaders/SpineTwoColor" })
        {
            var bytes = RenderEffectCompiler.CompileFile(Path.Combine(root, file + ".windfx.json"), "Metal");
            if (outputDirectory != null)
            {
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllBytes(Path.Combine(outputDirectory, Path.GetFileName(file) + ".windfx"), bytes);
            }
            var doc = WindFxDocument.Read(bytes);
            foreach (var pass in doc.Techniques.SelectMany(t => t.Passes))
                foreach (var group in pass.Shaders.GroupBy(s => s.Stage))
                    if (group.Count() != 2 || group.Any(s => s.Backend != "metal") ||
                        !group.Any(s => s.MinimumApiVersion == 230) || !group.Any(s => s.MaximumApiVersion == 229))
                        throw new Exception($"Missing Metal shader variants for {file}.");
        }
    }
}
