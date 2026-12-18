using System;
using System.Buffers.Binary;

namespace WindEngine.Graphics.Rendering;

/// <summary>WindFX shader selection shared by D3D10/11/12. A DXIL program also has a DXBC
/// container, so the first four bytes alone cannot determine shader compatibility.</summary>
internal static class Direct3DShaders
{
    internal static int ScoreGraphics(WindFxShader shader, D3DFeatureLevel level)
    {
        if (!TryReadProgram(shader, out uint model, out bool downlevel) || model > 0x50) return -1;
        if (downlevel)
        {
            bool level93 = shader.Profile.EndsWith("_level_9_3", StringComparison.OrdinalIgnoreCase);
            return level93 ? (level >= D3DFeatureLevel.Level93 ? 930 : -1) : 910;
        }
        int required = model switch { 0x40 => 1000, 0x41 => 1010, 0x50 => 1100, _ => -1 };
        return required <= level.Version() ? required : -1;
    }

    internal static int ScoreD3D12(WindFxShader shader, uint highest)
        => TryReadProgram(shader, out uint model, out _) && model >= 0x50 && model <= highest ? (int)model : -1;

    internal static bool IsCompute(WindFxShader shader, uint highest)
        => shader.Stage == WindFxShaderStage.Compute && TryReadProgram(shader, out uint model, out _) &&
           model >= 0x50 && model <= highest;

    private static bool TryReadProgram(WindFxShader shader, out uint model, out bool downlevel)
    {
        // Shader metadata is immutable after loading. Cache the decoded model, not
        // the compatibility decision, which depends on the current device.
        int info = System.Threading.Volatile.Read(ref shader.Direct3DProgramInfo);
        if (info == 0)
        {
            info = DecodeProgram(shader, out model, out downlevel)
                ? (int)model | (downlevel ? 0x100 : 0) : -1;
            System.Threading.Volatile.Write(ref shader.Direct3DProgramInfo, info);
        }
        model = (uint)(info & 255);
        downlevel = (info & 0x100) != 0;
        return info > 0;
    }

    private static bool DecodeProgram(WindFxShader shader, out uint model, out bool downlevel)
    {
        model = 0;
        downlevel = false;
        if (shader.CodeKind != WindFxShaderCodeKind.Binary) return false;
        ReadOnlySpan<byte> code = shader.Data.Span;
        if (code.Length < 32 || Read(code, 0) != 0x43425844 || Read(code, 24) != code.Length) return false;
        uint chunks = Read(code, 28);
        if (chunks > (code.Length - 32) / 4) return false;
        for (int i = 0; i < chunks; i++)
        {
            uint offset = Read(code, 32 + i * 4);
            if ((offset & 3) != 0 || offset < 32 + chunks * 4 || offset > code.Length - 8) return false;
            int start = (int)offset;
            uint size = Read(code, start + 4);
            if (size > code.Length - start - 8) return false;
            uint kind = Read(code, start);
            if (kind == 0x396e6f41) downlevel = true; // Aon9
            bool dxil = kind == 0x4c495844;
            if (!dxil && kind != 0x52444853 && kind != 0x58454853) continue; // SHDR / SHEX
            if (size < 8 || (size & 3) != 0 || Read(code, start + 12) != size / 4 || model != 0 ||
                dxil && (size < 24 || Read(code, start + 16) != 0x4c495844) ||
                !string.Equals(shader.Format, dxil ? "dxil" : "dxbc", StringComparison.OrdinalIgnoreCase))
                return false;
            uint version = Read(code, start + 8);
            uint stage = shader.Stage switch { WindFxShaderStage.Vertex => 1u, WindFxShaderStage.Fragment => 0u, _ => 5u };
            if (version >> 16 != stage) return false;
            model = version & 0xff;
            if (dxil != (model >= 0x60)) return false;
        }

        if (model is not (0x40 or 0x41 or 0x50 or 0x51 or >= 0x60 and <= 0x69)) return false;
        // Keep older profile-less binaries usable. For 10Level9 the SM4 header cannot
        // distinguish 9.1 from 9.3, so require an explicit downlevel profile.
        if (string.IsNullOrEmpty(shader.Profile)) return !downlevel;
        string prefix = shader.Stage switch { WindFxShaderStage.Vertex => "vs_", WindFxShaderStage.Fragment => "ps_", _ => "cs_" };
        string profile = shader.Profile.ToLowerInvariant();
        if (!profile.StartsWith("sm_", StringComparison.Ordinal) && !profile.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        string versionName = profile.Substring(3);
        if (downlevel) return model == 0x40 && versionName is "4_0_level_9_1" or "4_0_level_9_3";
        return versionName == $"{model >> 4}_{model & 15}";
    }

    private static uint Read(ReadOnlySpan<byte> code, int start)
        => BinaryPrimitives.ReadUInt32LittleEndian(code.Slice(start, 4));
}
