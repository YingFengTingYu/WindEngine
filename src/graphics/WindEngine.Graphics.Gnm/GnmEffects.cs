using System.Buffers.Binary;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

public sealed unsafe partial class GnmGraphicsDriver
{
    private readonly Dictionary<RenderEffectProgram, Program> programs = new();
    private Program selected;
    private Image namedSource, namedDetail;

    private sealed class Program
    {
        internal readonly nint Handle;
        internal readonly bool Table, Dual;
        internal readonly float[] Constants;
        private readonly int[] registers;

        internal Program(nint device, RenderEffectProgram key)
        {
            var vertex = key.Vertex.Data.Span;
            var fragment = key.Fragment.Data.Span;
            if (fragment.Length < 16)
                throw new InvalidDataException("Expected a GFX7 sprite program.");
            uint layout = BinaryPrimitives.ReadUInt16LittleEndian(fragment[6..]);
            if (layout > 3 || !fragment[..4].SequenceEqual(layout == 0 ? "GPS1"u8 : "GPS2"u8))
                throw new InvalidDataException("Invalid GNM sprite layout.");
            Table = (layout & 1) != 0;
            Dual = (layout & 2) != 0;
            uint bytes = BinaryPrimitives.ReadUInt32LittleEndian(fragment[8..]);
            if (bytes > RenderEffectParameterSnapshot.Capacity * sizeof(float) || bytes % 16 != 0)
                throw new InvalidDataException("Invalid GNM constant buffer length.");

            Constants = new float[bytes / sizeof(float)];
            registers = new int[bytes / 16];
            Array.Fill(registers, -1);
            int textures = 0;
            foreach (var field in key.Fragment.Parameters)
            {
                if (field.Type == WindFxParameterType.Texture && field.Binding is 0 or 1 &&
                    field.Space == 0 && (textures & (1 << field.Binding)) == 0)
                {
                    textures |= 1 << field.Binding;
                    continue;
                }
                if (field.Type != WindFxParameterType.Vector4 || field.Offset < 0 || field.Offset >= bytes ||
                    field.Offset % 16 != 0 || field.Size != 16 || registers[field.Offset / 16] != -1)
                    throw new NotSupportedException($"Unsupported GNM shader parameter {field.Name}.");

                int offset = 0;
                foreach (var parameter in key.Layout)
                {
                    int length = RenderEffectParameterLayout.GetComponentCount(parameter.Type);
                    if (length > 4 || (offset & 3) + length > 4) offset = (offset + 3) & ~3;
                    if (parameter.Name == field.Name && parameter.Type == field.Type)
                    {
                        registers[field.Offset / 16] = offset;
                        break;
                    }
                    offset += length;
                }
            }
            if (Table && (textures & 2) == 0)
                throw new InvalidDataException("GNM is missing the second sampler binding.");
            if (Array.IndexOf(registers, -1) >= 0)
                throw new NotSupportedException("WindFX does not define every GNM uniform register.");

            fixed (byte* vs = vertex, ps = fragment)
                Check(CreateProgram(device, vs, vertex.Length, ps, fragment.Length, out Handle), "create WindFX program");
        }

        internal void SetConstants(in RenderEffectParameterSnapshot parameters)
        {
            ReadOnlySpan<float> snapshot = parameters.AsReadOnlySpan();
            for (int i = 0; i < registers.Length; ++i)
                snapshot.Slice(registers[i], 4).CopyTo(Constants.AsSpan(i * 4));
        }
    }

    private bool PrepareProgram(RenderEffectProgram key)
    {
        if (programs.ContainsKey(key)) return true;
        try
        {
            programs.Add(key, new Program(device, key));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Debug.Log(DebugType.Warn, $"[GNM] Unsupported WindFX program. {e.Message}");
            return false;
        }
    }
}
