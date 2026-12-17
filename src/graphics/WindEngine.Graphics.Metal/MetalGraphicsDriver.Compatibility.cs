using WindEngine.Graphics.Rendering;
#if !VISIONOS
using global::Metal;
using System.Text.RegularExpressions;
#endif

namespace WindEngine.Graphics.Metal;

public unsafe sealed partial class MetalGraphicsDriver : IGraphicsProfileSource
{
    private readonly MTLCompileOptions compileOptions = new();
    private readonly IMTLLibrary batchLibrary;
    private readonly MetalFeatures features;

    internal uint ShaderApiVersion { get; }
    GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Native,
        NoMsaa: !features.Msaa4x, ShaderPipeline: true);

    private static IMTLLibrary CreateBatchLibrary(IMTLDevice device, MTLCompileOptions options, out uint apiVersion)
    {
#if !VISIONOS
        var minimum = OperatingSystem.IsTvOS() || (OperatingSystem.IsIOS() && !OperatingSystem.IsMacCatalyst())
            ? MTLLanguageVersion.v1_0 : MTLLanguageVersion.v1_1;
        // Cap the actual compiler as well as the reported profile for compatibility testing.
        var maximum = Environment.GetEnvironmentVariable("WINDENGINE_METAL_MAX_MSL") switch
        {
            "1.0" => minimum,
            "1.1" => MTLLanguageVersion.v1_1,
            "1.2" => MTLLanguageVersion.v1_2,
            "2.0" => MTLLanguageVersion.v2_0,
            "2.1" => MTLLanguageVersion.v2_1,
            "2.2" when OperatingSystem.IsIOSVersionAtLeast(13) || OperatingSystem.IsTvOSVersionAtLeast(13) ||
                OperatingSystem.IsMacOSVersionAtLeast(10, 15) || OperatingSystem.IsMacCatalystVersionAtLeast(13, 1)
                => MTLLanguageVersion.v2_2,
            _ => options.LanguageVersion
        };
        if (maximum < options.LanguageVersion) options.LanguageVersion = maximum;
#endif
        var library = device.CreateLibrary(ShaderSource, options, out var error);
#if !VISIONOS
        // An older compiler may reject the SDK default. Keep the successful standard for every pipeline.
        ReadOnlySpan<MTLLanguageVersion> fallbacks =
            [MTLLanguageVersion.v2_0, MTLLanguageVersion.v1_2, MTLLanguageVersion.v1_1, minimum];
        foreach (var version in fallbacks)
        {
            if (library != null) break;
            if (version >= options.LanguageVersion) continue;
            options.LanguageVersion = version;
            library = device.CreateLibrary(ShaderSource, options, out error);
        }
        apiVersion = options.LanguageVersion switch
        {
            >= MTLLanguageVersion.v2_0 => 200,
            MTLLanguageVersion.v1_2 => 120,
            MTLLanguageVersion.v1_1 => 110,
            _ => 100
        };
#else
        apiVersion = 200;
#endif
        return library ?? throw new InvalidOperationException("Metal shader compilation failed: " + error?.LocalizedDescription);
    }

    private IMTLLibrary CompileShader(string source, string stage)
    {
#if !VISIONOS
        // Slang emits stage attributes introduced in MSL 2.3, even for WindFx targeting 2.0.
        if (compileOptions.LanguageVersion < MTLLanguageVersion.v2_3)
            source = PrepareLegacyShader(source);
#endif
        return device.CreateLibrary(source, compileOptions, out var error)
            ?? throw new InvalidOperationException($"Metal {stage} shader compilation failed: {error?.LocalizedDescription}");
    }

#if !VISIONOS
    private static string PrepareLegacyShader(string source)
    {
        source = source.Replace("[[vertex]]", "vertex").Replace("[[fragment]]", "fragment").Replace("[[kernel]]", "kernel");
        // Older MSL forbids default construction or assignment of texture and sampler handles.
        // Fold Slang's consecutive field assignments into an aggregate only for a complete,
        // declaration-ordered initializer. WindFx can include #line directives between assignments.
        const string initialization = @"thread (KernelContext_\d+) (kernelContext_\d+);" +
            @"(?:\s*(?:#line[^\n]*\n\s*)?\(&\2\)->(\w+) = (\w+);)+";
        return Regex.Replace(source, initialization, match =>
        {
            string type = match.Groups[1].Value;
            var definition = Regex.Match(source, @"\bstruct " + type + @"\s*\{([^{}]*)\};");
            if (!definition.Success) return match.Value;
            var fields = Regex.Matches(definition.Groups[1].Value, @"(\w+)\s*;");
            var assigned = match.Groups[3].Captures;
            if (fields.Count != assigned.Count) return match.Value;
            for (int i = 0; i < fields.Count; i++)
                if (fields[i].Groups[1].Value != assigned[i].Value) return match.Value;

            string values = string.Join(", ", match.Groups[4].Captures.Select(value => value.Value));
            return $"thread {type} {match.Groups[2].Value} = {{ {values} }};";
        }, RegexOptions.CultureInvariant);
    }
#endif

    private readonly record struct MetalFeatures(int MaxTextureSize, bool Instancing, bool Msaa4x,
        bool AppleFormats = false, bool Astc = false, bool AstcHdr = false, bool Bc = false)
    {
        internal static MetalFeatures Query(IMTLDevice device, uint apiVersion)
        {
#if VISIONOS
            bool large = device.SupportsFamily(MTLGpuFamily.Apple3) || device.SupportsFamily(MTLGpuFamily.Mac2);
            return new(large ? 16384 : 8192, true, large && device.SupportsTextureSampleCount(IMultisampleRenderTargetDriver.SampleCount));
#else
            bool apple, astc, hdr = false, apple3OrMac2;
            if (OperatingSystem.IsIOSVersionAtLeast(13) || OperatingSystem.IsTvOSVersionAtLeast(13) ||
                OperatingSystem.IsMacOSVersionAtLeast(10, 15) || OperatingSystem.IsMacCatalystVersionAtLeast(13, 1))
            {
                apple = device.SupportsFamily(MTLGpuFamily.Apple1);
                astc = device.SupportsFamily(MTLGpuFamily.Apple2);
                apple3OrMac2 = device.SupportsFamily(MTLGpuFamily.Apple3) || device.SupportsFamily(MTLGpuFamily.Mac2);
#if TVOS
                hdr = OperatingSystem.IsTvOSVersionAtLeast(16) && device.SupportsFamily(MTLGpuFamily.Apple8);
#else
                hdr = (OperatingSystem.IsIOSVersionAtLeast(14) || OperatingSystem.IsMacOSVersionAtLeast(11) ||
                    OperatingSystem.IsMacCatalystVersionAtLeast(14)) && device.SupportsFamily(MTLGpuFamily.Apple6);
#endif
            }
            else
            {
                // supportsFamily: is absent on the original Metal runtimes.
#if MACOS
                apple = astc = false;
                apple3OrMac2 = OperatingSystem.IsMacOSVersionAtLeast(10, 14) && device.SupportsFeatureSet(MTLFeatureSet.macOS_GPUFamily2_v1);
#elif TVOS
                apple = astc = true;
                apple3OrMac2 = OperatingSystem.IsTvOSVersionAtLeast(11) && device.SupportsFeatureSet(MTLFeatureSet.tvOS_GPUFamily2_v1);
#elif IOS
                apple = true;
                astc = device.SupportsFeatureSet(MTLFeatureSet.iOS_GPUFamily2_v1);
                apple3OrMac2 = device.SupportsFeatureSet(MTLFeatureSet.iOS_GPUFamily3_v1);
#else
                apple = astc = apple3OrMac2 = false;
#endif
            }

            bool bc = OperatingSystem.IsMacOSVersionAtLeast(11) || OperatingSystem.IsIOSVersionAtLeast(16, 4) ||
                OperatingSystem.IsTvOSVersionAtLeast(16, 4) || OperatingSystem.IsMacCatalystVersionAtLeast(16, 4)
                ? device.SupportsBCTextureCompression : OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();
            if (apiVersion < 200) return new(8192, false, false, apple, astc, hdr, bc);
            bool instancing = apple3OrMac2 || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();
            // The scene target is reloaded after pass switches. A resolve alone would discard its samples.
            bool msaa = apple3OrMac2 && device.SupportsTextureSampleCount(IMultisampleRenderTargetDriver.SampleCount);
            return new(apple3OrMac2 ? 16384 : 8192, instancing, msaa, apple, astc, hdr, bc);
#endif
        }

#if !VISIONOS
        // Metal validation can abort before a probe of an unsupported pixel format returns null.
        internal bool SupportsFormat(MTLPixelFormat format) => (ulong)format switch
        {
            0 => false,
#if (IOS || TVOS) && !MACCATALYST
            // Simulator advertises an Apple family but rejects packed 16-bit and PVRTC descriptors.
            >= 40 and <= 43 or >= 160 and <= 167 when ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR => false,
#endif
            >= 40 and <= 43 or >= 160 and <= 183 => AppleFormats, // packed 16-bit, PVRTC, EAC and ETC2
            >= 130 and <= 153 => Bc,
            >= 204 and <= 218 => Astc,
            >= 222 and <= 236 => AstcHdr,
            _ => true
        };
#endif
    }
}
