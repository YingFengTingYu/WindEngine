using System.Runtime.InteropServices;

namespace WindEngine.Build.Shaders;

// DXIL matches stage signatures by both semantic and register. When Slang drops
// an unused input (e.g. UV at location 0), DXC otherwise packs the remaining
// colour into register 0 instead of 1. Restore the unused declarations only on
// the path to DXIL. They require no loads and do not change the shader body.
internal sealed class SdlGpuLinker
{
    private enum Scalar { Float, Int, UInt }
    private readonly record struct Shape(Scalar Kind, uint Width);
    private readonly Dictionary<uint, Shape> varyings = [];
    private readonly Dictionary<Shape, uint> types = [];
    private readonly Dictionary<uint, uint> inputPointers = [];
    private readonly int entry, annotations, functions;

    private SdlGpuLinker(ReadOnlySpan<uint> words, uint storage)
    {
        Dictionary<uint, Shape> shapes = [];
        Dictionary<uint, uint> locations = [];
        Dictionary<uint, uint> pointers = [];
        for (int i = 5; i < words.Length;)
        {
            int length = (int)(words[i] >> 16);
            if (length == 0 || length > words.Length - i)
                throw new InvalidDataException("Truncated SDL GPU shader interface.");
            ReadOnlySpan<uint> op = words.Slice(i, length);
            switch (op[0] & 65535)
            {
                case 15: entry = i; break; // OpEntryPoint
                case 21 when length == 4 && op[2] == 32:
                    shapes[op[1]] = new(op[3] == 0 ? Scalar.UInt : Scalar.Int, 1);
                    break;
                case 22 when length == 3 && op[2] == 32:
                    shapes[op[1]] = new(Scalar.Float, 1);
                    break;
                case 23 when length == 4 && shapes.TryGetValue(op[2], out var component):
                    shapes[op[1]] = new(component.Kind, op[3]);
                    break;
                case 32 when length == 4: // OpTypePointer
                    pointers[op[1]] = op[3];
                    if (op[2] == 1) inputPointers[op[3]] = op[1];
                    break;
                case 54: // OpFunction
                    functions = i;
                    break;
                case 59 when length >= 4 && op[3] == storage && locations.TryGetValue(op[2], out var location):
                    if (!shapes.TryGetValue(pointers.GetValueOrDefault(op[1]), out var shape))
                        throw new NotSupportedException($"SDL GPU varying {location} requires a 32-bit scalar or vector.");
                    if (!varyings.TryAdd(location, shape))
                        throw new InvalidDataException($"Duplicate SDL GPU varying {location}.");
                    break;
                case 71: // OpDecorate Location
                    if (annotations == 0) annotations = i;
                    if (length == 4 && op[2] == 30) locations[op[1]] = op[3];
                    break;
            }
            if (functions != 0) break;
            i += length;
        }
        foreach (var (id, shape) in shapes) types[shape] = id;
    }

    internal static ReadOnlySpan<byte> Link(ReadOnlySpan<byte> vertex, ReadOnlySpan<byte> fragment)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(fragment);
        SdlGpuLinker vs = new(MemoryMarshal.Cast<byte, uint>(vertex), 3);
        SdlGpuLinker ps = new(words, 1);
        foreach (var (location, shape) in ps.varyings)
        {
            if (!vs.varyings.Remove(location, out var output) || output != shape)
                throw new InvalidDataException($"Incompatible SDL GPU varying at location {location}.");
        }
        if (vs.varyings.Count == 0) return fragment;
        return ps.AddInputs(words, vs.varyings);
    }

    private byte[] AddInputs(ReadOnlySpan<uint> words, Dictionary<uint, Shape> missing)
    {
        int end = entry + (int)(words[entry] >> 16);
        if (entry == 0 || end > annotations || annotations >= functions || words[3] > 0x3fffff)
            throw new InvalidDataException("Invalid SPIR-V interface sections.");
        List<uint> ids = [], decorations = [], declarations = [];
        uint next = words[3];

        uint TypeId(Shape shape)
        {
            if (types.TryGetValue(shape, out uint type)) return type;
            uint id = next++;
            if (shape.Width > 1)
            {
                uint scalar = TypeId(new(shape.Kind, 1));
                declarations.AddRange([4u << 16 | 23, id, scalar, shape.Width]);
            }
            else if (shape.Kind == Scalar.Float)
                declarations.AddRange([3u << 16 | 22, id, 32]);
            else
                declarations.AddRange([4u << 16 | 21, id, 32, shape.Kind == Scalar.Int ? 1u : 0u]);
            return types[shape] = id;
        }

        foreach (var (location, shape) in missing.OrderBy(pair => pair.Key))
        {
            uint type = TypeId(shape);
            if (!inputPointers.TryGetValue(type, out uint pointer))
            {
                inputPointers[type] = pointer = next++;
                declarations.AddRange([4u << 16 | 32, pointer, 1, type]);
            }
            uint id = next++;
            ids.Add(id);
            decorations.AddRange([4u << 16 | 71, id, 30, location]);
            if (shape.Kind != Scalar.Float) decorations.AddRange([3u << 16 | 71, id, 14]); // Flat
            declarations.AddRange([4u << 16 | 59, pointer, id, 1]); // OpVariable Input
        }

        uint[] result = [.. words[..end], .. ids, .. words[end..annotations], .. decorations,
            .. words[annotations..functions], .. declarations, .. words[functions..]];
        result[3] = next;
        result[entry] = checked(result[entry] + ((uint)ids.Count << 16));
        return MemoryMarshal.AsBytes(result.AsSpan()).ToArray();
    }
}
