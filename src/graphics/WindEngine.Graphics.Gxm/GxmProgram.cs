using WindEngine.Graphics.Drawing;
using static Vita.SceGxmBlendFactor;

namespace WindEngine.Graphics.Gxm;

// Both built-in and WindFX programs use the same 32-byte sprite vertex ABI.
[StructLayout(LayoutKind.Sequential)]
internal struct GxmVertex
{
    internal float X, Y, U, V, R, G, B, A;
}

internal unsafe sealed partial class GxmProgram : IDisposable
{
    private readonly SceGxmShaderPatcher* patcher;
    private SceGxmProgram* vs, fs;
    private SceGxmRegisteredProgram* vsId, fsId;
    private SceGxmVertexProgram* vertex;
    private SceGxmProgramParameter* wvp;
    private readonly uint vertexUniformBytes, fragmentUniformBytes;
    private readonly Dictionary<(int Mode, SceGxmMultisampleMode Samples), nint> fragments = new();

    internal static byte[] Embedded(string name)
    {
        using var stream = typeof(GxmProgram).Assembly.GetManifestResourceStream("Gxm." + name + ".gxp")
            ?? throw new InvalidOperationException($"Missing GXM shader {name}");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static SceGxmProgram* Copy(ReadOnlySpan<byte> code)
    {
        if (code.Length < 128 || !code.StartsWith("GXP\0"u8) ||
            BitConverter.ToUInt32(code[8..]) > code.Length)
            throw new ArgumentException("Expected a complete GXP program.");
        var p = (SceGxmProgram*)NativeMemory.Alloc((uint)code.Length);
        code.CopyTo(new Span<byte>(p, code.Length));
        return p;
    }

    internal GxmProgram(SceGxmShaderPatcher* patcher, ReadOnlySpan<byte> vertexCode, ReadOnlySpan<byte> fragmentCode)
    {
        this.patcher = patcher;
        try
        {
            vs = Copy(vertexCode);
            fs = Copy(fragmentCode);
            Check(sceGxmProgramCheck(vs));
            Check(sceGxmProgramCheck(fs));
            if (sceGxmProgramGetType(vs) != SceGxmProgramType.SCE_GXM_VERTEX_PROGRAM ||
                sceGxmProgramGetType(fs) != SceGxmProgramType.SCE_GXM_FRAGMENT_PROGRAM)
                throw new ArgumentException("Invalid GXP stage pair.");
            vertexUniformBytes = sceGxmProgramGetDefaultUniformBufferSize(vs);
            fragmentUniformBytes = sceGxmProgramGetDefaultUniformBufferSize(fs);
            SceGxmRegisteredProgram* id;
            Check(sceGxmShaderPatcherRegisterProgram(patcher, vs, &id));
            vsId = id;
            Check(sceGxmShaderPatcherRegisterProgram(patcher, fs, &id));
            fsId = id;
            var attributes = stackalloc SceGxmVertexAttribute[3];
            attributes[0] = Attribute("aPosition\0"u8, 0, 2);
            attributes[1] = Attribute("aTexcoord\0"u8, 8, 2);
            attributes[2] = Attribute("aColor\0"u8, 16, 4);
            var stream = new SceGxmVertexStream
            {
                stride = (ushort)sizeof(GxmVertex),
                indexSource = (ushort)SceGxmIndexSource.SCE_GXM_INDEX_SOURCE_INDEX_16BIT
            };
            SceGxmVertexProgram* program;
            Check(sceGxmShaderPatcherCreateVertexProgram(patcher, vsId, attributes, 3, &stream, 1, &program));
            vertex = program;
            wvp = Parameter(vs, "wvp\0"u8);
        }
        catch { Dispose(); throw; }
    }

    private static SceGxmProgramParameter* Parameter(SceGxmProgram* program, ReadOnlySpan<byte> name)
    {
        fixed (byte* text = name)
        {
            var p = sceGxmProgramFindParameterByName(program, text);
            if (p == null) throw new InvalidOperationException("Missing GXM parameter " + System.Text.Encoding.UTF8.GetString(name));
            return p;
        }
    }

    private SceGxmVertexAttribute Attribute(ReadOnlySpan<byte> name, ushort offset, byte components) => new()
    {
        offset = offset,
        format = (byte)SceGxmAttributeFormat.SCE_GXM_ATTRIBUTE_FORMAT_F32,
        componentCount = components,
        regIndex = (ushort)sceGxmProgramParameterGetResourceIndex(Parameter(vs, name))
    };

    internal const int Replace = -1;

    private SceGxmFragmentProgram* Fragment(int mode, SceGxmMultisampleMode samples)
    {
        if (fragments.TryGetValue((mode, samples), out nint value)) return (SceGxmFragmentProgram*)value;
        var blend = new SceGxmBlendInfo
        {
            colorMask = (byte)SceGxmColorMask.SCE_GXM_COLOR_MASK_ALL,
            colorFunc = (uint)SceGxmBlendFunc.SCE_GXM_BLEND_FUNC_ADD,
            alphaFunc = (uint)SceGxmBlendFunc.SCE_GXM_BLEND_FUNC_ADD,
            colorSrc = (uint)SCE_GXM_BLEND_FACTOR_ONE, alphaSrc = (uint)SCE_GXM_BLEND_FACTOR_ONE,
            colorDst = (uint)SCE_GXM_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA,
            alphaDst = (uint)SCE_GXM_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA
        };
        switch (mode)
        {
            case Replace: break;
            case (int)DrawMode.Normal: break;
            case (int)DrawMode.Additive:
                blend.colorDst = (uint)SCE_GXM_BLEND_FACTOR_ONE;
                blend.alphaSrc = (uint)SCE_GXM_BLEND_FACTOR_ZERO;
                blend.alphaDst = (uint)SCE_GXM_BLEND_FACTOR_ONE;
                break;
            case (int)DrawMode.Multiply: blend.colorSrc = (uint)SCE_GXM_BLEND_FACTOR_DST_COLOR; break;
            case (int)DrawMode.Screen: blend.colorDst = (uint)SCE_GXM_BLEND_FACTOR_ONE_MINUS_SRC_COLOR; break;
            case (int)DrawMode.SourceAlphaDestinationAlpha:
                blend.colorDst = blend.alphaDst = (uint)SCE_GXM_BLEND_FACTOR_DST_ALPHA;
                blend.alphaSrc = (uint)SCE_GXM_BLEND_FACTOR_SRC_ALPHA;
                break;
            default: throw new NotSupportedException($"GXM blend mode {mode}");
        }
        SceGxmFragmentProgram* result;
        fragments.EnsureCapacity(fragments.Count + 1);
        Check(sceGxmShaderPatcherCreateFragmentProgram(patcher, fsId,
            SceGxmOutputRegisterFormat.SCE_GXM_OUTPUT_REGISTER_FORMAT_UCHAR4,
            samples, mode == Replace ? null : &blend, vs, &result));
        fragments.Add((mode, samples), (nint)result);
        return result;
    }

    internal void Bind(GxmDevice device, SceGxmContext* context, int mode, GxmTexture target)
    {
        sceGxmSetVertexProgram(context, vertex);
        sceGxmSetFragmentProgram(context, Fragment(mode, target.Multisample));
        void* uniforms = device.BindUniforms(vertexUniformBytes, fragment: false);
        // Map the top-left pixel origin to clip space, positive y down.
        float* matrix = stackalloc float[16]
        {
            2f/target.Width,0,0,0, 0,-2f/target.Height,0,0, 0,0,-2,0, -1,1,1,1
        };
        Check(sceGxmSetUniformDataF(uniforms, wvp, 0, 16, matrix));
        BindParameters(device, context, uniforms);
    }

    public void Dispose()
    {
        foreach (var program in fragments.Values)
            sceGxmShaderPatcherReleaseFragmentProgram(patcher, (SceGxmFragmentProgram*)program);
        fragments.Clear();
        if (vertex != null) sceGxmShaderPatcherReleaseVertexProgram(patcher, vertex);
        if (fsId != null) sceGxmShaderPatcherUnregisterProgram(patcher, fsId);
        if (vsId != null) sceGxmShaderPatcherUnregisterProgram(patcher, vsId);
        NativeMemory.Free(vs);
        NativeMemory.Free(fs);
        vs = fs = null;
        vertex = null;
        fsId = vsId = null;
    }
}
