using System.Buffers.Binary;

namespace WindEngine.Fonts.OpenType;

internal sealed partial class Cff2Instance
{
    private sealed class CharString(FontTable[] globals, FontTable[] locals, float[][] regions, int initialRegion)
    {
        private readonly List<float> stack = new();
        private readonly MemoryStream bytes = new();
        private int activeRegion = initialRegion, stems, remaining = 200_000;

        internal byte[] Expand(FontTable data)
        {
            Execute(data, 0);
            bytes.WriteByte(14);
            return bytes.ToArray();
        }

        private void Execute(FontTable data, int depth)
        {
            if (depth > 16) throw new InvalidDataException("CFF2 subroutine nesting limit.");
            for (int at = 0; at < data.Length;)
            {
                if (--remaining < 0) throw new InvalidDataException("CFF2 instruction limit.");
                int op = data.U8(at++);
                if (op == 28 || op >= 32)
                {
                    if (stack.Count >= 513) throw new InvalidDataException("CFF2 operand stack overflow.");
                    stack.Add(Number(data, ref at, op));
                    continue;
                }
                if (op is 10 or 29)
                {
                    var subs = op == 10 ? locals : globals;
                    int bias = subs.Length < 1240 ? 107 : subs.Length < 33900 ? 1131 : 32768;
                    Execute(subs[bias + Pop()], depth + 1);
                    continue;
                }
                if (op is 11 or 14) return;
                if (op == 15) { activeRegion = Pop(); continue; }
                if (op == 16)
                {
                    int n = Pop();
                    var weights = regions[activeRegion];
                    int first = checked(stack.Count - n * (weights.Length + 1));
                    if (first < 0 || n < 1) throw new InvalidDataException("Invalid CFF2 blend stack.");
                    for (int j = 0; j < n; j++)
                        for (int k = 0; k < weights.Length; k++)
                            stack[first + j] += stack[first + n + j * weights.Length + k] * weights[k];
                    stack.RemoveRange(first + n, stack.Count - first - n);
                    continue;
                }
                if (op is 1 or 3 or 18 or 23 or 19 or 20)
                {
                    stems += stack.Count / 2;
                    if (op is 19 or 20) at += (stems + 7) / 8;
                }
                else
                {
                    int escaped = op == 12 ? data.U8(at++) : 0;
                    if (stack.Count <= 48) Emit(0, stack.Count, op, escaped);
                    else Split(op);
                }
                stack.Clear();
            }
        }

        private int Pop()
        {
            int n = checked((int)stack[^1]);
            stack.RemoveAt(stack.Count - 1);
            return n;
        }

        // CFF2 permits 513 operands; classic Type 2 accepts at most 48 per instruction.
        private void Split(int op)
        {
            int i = 0, n = stack.Count;
            switch (op)
            {
                case 5: case 8:
                    int group = op == 5 ? 2 : 6;
                    for (; i < n; i += group) Emit(i, group, op);
                    break;
                case 6: case 7:
                    for (; i < n; i++) Emit(i, 1, (i & 1) == 0 ? op : 13 - op);
                    break;
                case 24:
                    for (; i < n - 2; i += 6) Emit(i, 6, 8);
                    Emit(i, 2, 5);
                    break;
                case 25:
                    for (; i < n - 6; i += 2) Emit(i, 2, 5);
                    Emit(i, 6, 8);
                    break;
                case 26: case 27:
                    int first = 4 + (n & 1);
                    Emit(0, first, op);
                    for (i = first; i < n; i += 4) Emit(i, 4, op);
                    break;
                case 30: case 31:
                    for (; i < n; i += 4)
                    {
                        int take = n - i == 5 ? 5 : 4;
                        Emit(i, take, op);
                        if (take == 5) break;
                        op = 61 - op;
                    }
                    break;
                default: throw new InvalidDataException("Invalid CFF2 path operand count.");
            }
        }

        private void Emit(int start, int count, int op, int escaped = 0)
        {
            Span<byte> value = stackalloc byte[4];
            for (int i = start; i < start + count; i++)
            {
                float f = stack[i];
                if (f == (int)f && f is >= -107 and <= 107) bytes.WriteByte((byte)(f + 139));
                else if (f == (int)f && f is >= short.MinValue and <= short.MaxValue)
                {
                    bytes.WriteByte(28);
                    BinaryPrimitives.WriteInt16BigEndian(value, (short)f); bytes.Write(value[..2]);
                }
                else
                {
                    bytes.WriteByte(255);
                    BinaryPrimitives.WriteInt32BigEndian(value, checked((int)Math.Round(f * 65536.0))); bytes.Write(value);
                }
            }
            bytes.WriteByte((byte)op);
            if (op == 12) bytes.WriteByte((byte)escaped);
        }
    }
}
