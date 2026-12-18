using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace WindEngine.Build.Shaders;

// SDL_shadercross loads DXC and SPIRV-Cross dynamically. Serialize its process-wide
// init/quit pair, and release both output buffers with the matching SDL allocator.
internal static unsafe partial class SdlShaderCross
{
    private static readonly object Gate = new();

    internal static (byte[] Dxil, byte[] Msl, string MetalEntry) Convert(ReadOnlySpan<byte> spirv, string entry, WindFxShaderStage stage,
        ReadOnlySpan<byte> dxilInput = default)
    {
        NativeShaderLibraries.EnsureShaderCross();
        lock (Gate)
        {
            if (!SDL_ShaderCross_Init()) throw Error("initialize SDL_shadercross");
            byte* dxil = null;
            byte* msl = null;
            try
            {
                if (dxilInput.IsEmpty) dxilInput = spirv;
                fixed (byte* code = spirv, linked = dxilInput, name = Encoding.UTF8.GetBytes(entry + "\0"))
                {
                    SpirvInfo info = new() { Code = linked, Length = (nuint)dxilInput.Length, Entry = name, Stage = stage };
                    nuint length;
                    dxil = SDL_ShaderCross_CompileDXILFromSPIRV(&info, &length);
                    if (dxil == null) throw Error("compile DXIL");
                    info.Code = code;
                    info.Length = (nuint)spirv.Length;
                    msl = SDL_ShaderCross_TranspileMSLFromSPIRV(&info);
                    if (msl == null) throw Error("generate Metal source");

                    string source = Marshal.PtrToStringUTF8((nint)msl)!.ReplaceLineEndings("\n").TrimEnd() + "\n";
                    byte[] binary = new ReadOnlySpan<byte>(dxil, checked((int)length)).ToArray();
                    ValidateDxil(binary, stage);
                    return (binary, Encoding.UTF8.GetBytes(source), MetalEntry(source, stage));
                }
            }
            finally
            {
                SDL_free(dxil);
                SDL_free(msl);
                SDL_ShaderCross_Quit();
            }
        }
    }

    // DXBC is also the container signature for older shader models. Check the
    // program part and stage before accepting precompiled WindFX resources.
    internal static void ValidateDxil(ReadOnlySpan<byte> data, WindFxShaderStage stage)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(data);
        if (words.Length < 8 || (data.Length & 3) != 0 || !data.StartsWith("DXBC"u8) ||
            words[6] != data.Length || words[7] > words.Length - 8)
            throw new InvalidDataException("Invalid SDL GPU DXIL container.");
        int count = (int)words[7];
        uint kind = stage switch { WindFxShaderStage.Vertex => 1u, WindFxShaderStage.Fragment => 0u, _ => 5u };
        foreach (uint offset in words.Slice(8, count))
        {
            if ((offset & 3) != 0 || offset / 4 < 8 + count || offset > data.Length - 8)
                throw new InvalidDataException("Invalid SDL GPU DXIL part offset.");
            var part = words[((int)offset / 4)..];
            if (part[1] > (part.Length - 2) * 4)
                throw new InvalidDataException("Truncated SDL GPU DXIL part.");
            if (!data[(int)offset..].StartsWith("DXIL"u8)) continue;
            if (part[1] < 24 || part[3] != part[1] / 4 || part[2] >> 16 != kind ||
                !data[((int)offset + 16)..].StartsWith("DXIL"u8))
                throw new InvalidDataException($"Invalid SDL GPU DXIL {stage} program.");
            return;
        }
        throw new InvalidDataException("Missing SDL GPU DXIL program.");
    }

    internal static string MetalEntry(string source, WindFxShaderStage stage)
    {
        Match match = MetalFunction().Match(source);
        string expected = stage switch
        {
            WindFxShaderStage.Vertex => "vertex",
            WindFxShaderStage.Fragment => "fragment",
            _ => "kernel"
        };
        if (!match.Success || match.Groups[1].Value != expected)
            throw new InvalidDataException($"Missing Metal {expected} entry point.");
        return match.Groups[2].Value;
    }

    [GeneratedRegex(@"(?m)^[ \t]*(vertex|fragment|kernel)\s+\w+\s+(\w+)\s*\(")]
    private static partial Regex MetalFunction();

    private static InvalidDataException Error(string action) =>
        new($"Failed to {action}: {Marshal.PtrToStringUTF8(SDL_GetError())}");

    [StructLayout(LayoutKind.Sequential)]
    private struct SpirvInfo
    {
        internal byte* Code;
        internal nuint Length;
        internal byte* Entry;
        internal WindFxShaderStage Stage;
        internal uint Properties;
    }

    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern nint SDL_GetError();

    [DllImport("SDL3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_free(void* pointer);

    [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_ShaderCross_Init();

    [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_ShaderCross_Quit();

    [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte* SDL_ShaderCross_CompileDXILFromSPIRV(SpirvInfo* info, nuint* size);

    [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
    private static extern byte* SDL_ShaderCross_TranspileMSLFromSPIRV(SpirvInfo* info);
}
