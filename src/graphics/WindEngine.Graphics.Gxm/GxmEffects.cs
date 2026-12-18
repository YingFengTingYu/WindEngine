using System.Text;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Gxm;

public sealed unsafe partial class GxmGraphicsDriver
{
    private bool PrepareEffect(RenderEffectProgram key)
    {
        if (effects.ContainsKey(key)) return true;
        GxmProgram program = null;
        try
        {
            program = gpu.CreateProgram(key.Vertex.Data.Span, key.Fragment.Data.Span);
            program.Reflect(key.Layout);
            effects.Add(key, program);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Debug.Log(DebugType.Warn, $"[GXM] Cannot create WindFX program: {error.Message}");
            return false;
        }
        finally
        {
            if (program != null && !effects.ContainsKey(key)) program.Dispose();
        }
    }

    private GxmProgram SelectEffect(RenderEffectPass pass, RenderEffectParameterSnapshot parameters)
    {
        var program = effects[pass.Program];
        // FlushDraws has submitted the preceding batch. Always rebind the complete
        // per-pass state, including null samplers, before reusing the native program.
        program.SetParameters(parameters, pass.NamedTextures, this);
        return program;
    }
}

internal unsafe sealed partial class GxmProgram
{
    private readonly record struct Uniform(bool Fragment, nint Parameter, int Offset, uint Count);
    private sealed class Sampler(string name, uint slot)
    {
        internal readonly string Name = name;
        internal readonly uint Slot = slot;
        internal GxmTexture Texture;
    }
    private readonly List<Uniform> uniforms = new();
    private readonly List<Sampler> samplers = new();
    private RenderEffectParameterSnapshot constants;
    internal GxmTexture Source { get; private set; }

    internal void Reflect(IReadOnlyList<WindFxParameter> layout)
    {
        int offset = 0;
        foreach (var parameter in layout)
        {
            if (parameter.Name == "wvp" || parameter.Name.Contains('\0'))
                throw new NotSupportedException($"Invalid or reserved GXM name '{parameter.Name}'");
            int length = RenderEffectParameterLayout.GetComponentCount(parameter.Type);
            if (length > 4 || (offset & 3) + length > 4) offset = (offset + 3) & ~3;
            fixed (byte* name = Encoding.UTF8.GetBytes(parameter.Name + "\0"))
            {
                if (parameter.Type == WindFxParameterType.Texture)
                {
                    var p = sceGxmProgramFindParameterByName(fs, name);
                    if (p == null) continue;
                    if (sceGxmProgramParameterGetCategory(p) != SceGxmParameterCategory.SCE_GXM_PARAMETER_CATEGORY_SAMPLER)
                        throw new InvalidOperationException($"GXP parameter {parameter.Name} is not a sampler");
                    samplers.Add(new(parameter.Name, sceGxmProgramParameterGetResourceIndex(p)));
                }
                else if (length > 0)
                {
                    foreach (bool fragment in new[] { false, true })
                    {
                        var p = sceGxmProgramFindParameterByName(fragment ? fs : vs, name);
                        if (p == null) continue; // This pass does not consume that parameter.
                        if (sceGxmProgramParameterGetCategory(p) != SceGxmParameterCategory.SCE_GXM_PARAMETER_CATEGORY_UNIFORM ||
                            sceGxmProgramParameterGetType(p) != SceGxmParameterType.SCE_GXM_PARAMETER_TYPE_F32 ||
                            sceGxmProgramParameterGetComponentCount(p) * sceGxmProgramParameterGetArraySize(p) != length)
                            throw new NotSupportedException($"GXP expects a different type or width for {parameter.Name}");
                        uniforms.Add(new(fragment, (nint)p, offset, (uint)length));
                    }
                }
            }
            offset += length;
        }
    }

    internal void SetParameters(RenderEffectParameterSnapshot values, IReadOnlyDictionary<string, Image> textures, GxmGraphicsDriver driver)
    {
        constants = values;
        Source = null;
        foreach (var sampler in samplers)
        {
            sampler.Texture = textures != null && textures.TryGetValue(sampler.Name, out var image)
                ? driver.TextureOf(image) : null;
            if (sampler.Slot == 0) Source = sampler.Texture;
            else if (sampler.Texture == null) throw new InvalidOperationException($"Missing GXM sampler {sampler.Name}");
        }
    }

    private void BindParameters(GxmDevice device, SceGxmContext* context, void* vertexBuffer)
    {
        void* fragmentBuffer = null;
        foreach (var u in uniforms)
        {
            if (u.Fragment && fragmentBuffer == null)
                fragmentBuffer = device.BindUniforms(fragmentUniformBytes, fragment: true);
            fixed (float* data = &constants[u.Offset])
                Check(sceGxmSetUniformDataF(u.Fragment ? fragmentBuffer : vertexBuffer,
                    (SceGxmProgramParameter*)u.Parameter, 0, u.Count, data));
        }
        foreach (var sampler in samplers)
        {
            if (sampler.Slot == 0) continue;
            var descriptor = sampler.Texture.Texture;
            Check(sceGxmSetFragmentTexture(context, sampler.Slot, &descriptor));
        }
    }
}
