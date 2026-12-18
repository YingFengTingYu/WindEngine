namespace WindEngine.Shaders.Compiler.Gxm
{
    public sealed partial class GxpCompiler
    {
        // These values are hardware fields. The allocator only deals in virtual
        // registers and resolves them to scalar indices just before encoding.
        internal enum Bank { Temp = 0, Output = 1, Primary = 2, Secondary = 3 }
        internal enum Alu { Mul = 0, Add = 1, Frac = 2, Min = 5, Max = 6, Dot = 7 }
        internal enum Modifier { None = 0, Negate = 1, Absolute = 2 }
        internal enum Predicate { Always = 0, P0 = 1, NotP0 = 5 }
        internal enum Comparison { Less, Greater, LessEqual, GreaterEqual, Equal, NotEqual }
        internal readonly record struct PhysicalReg(Bank Bank, int Index);

        // USSE2, single phase, F32. Base words include the fixed fields for the
        // supported form of each instruction. Bits are numbered from the LSB.
        internal static class Usse
        {
            internal const ulong Phase = 0xfa44070000000000UL;
            internal const ulong EmitVertex = 0xfb275000a0200000UL;
            internal const ulong SampleNop = 0xf800094000000000UL;
            internal const ulong SecondaryEnd = 0xf804014000000000UL;

            private const ulong BranchRelative = 0xf800004000000000UL;
            private const ulong V32Nmad = 0x0880000000000000UL;
            private const ulong VTestSubtractP0 = 0x4888800100038000UL;
            private const ulong VComp = 0x3080000000000000UL;
            private const ulong Sample2DF32 = 0xe080c40000000000UL;
            private const ulong VPackF32ToF16 = 0x40840d7c00198000UL;

            private static ulong Bits(int value, int shift) => (ulong)(uint)value << shift;
            private static ulong BankAt(PhysicalReg r, int shift) => Bits((int)r.Bank, shift);
            private static ulong Scalar(int index, int shift)
            {
                if ((uint)index >= 128)
                {
                    throw new InvalidDataException($"USSE register out of range: {index}");
                }

                return Bits(index, shift);
            }

            // Six-bit vector register fields count pairs of scalar registers.
            private static ulong Pair(int index, int shift)
            {
                if ((index & 1) != 0)
                {
                    throw new InvalidDataException($"Unaligned USSE register pair: {index}");
                }

                return Scalar(index, 0) / 2 << shift;
            }

            internal static ulong Branch(int delta, Predicate predicate)
            {
                // Signed 20-bit displacement in instructions, relative to the branch itself.
                const int sign = 1 << 19;
                if (delta is < -sign or >= sign)
                {
                    throw new InvalidDataException("USSE branch out of range");
                }

                return BranchRelative | Bits((int)predicate, 56) | (uint)(delta & (2 * sign - 1));
            }

            internal static ulong Arithmetic(PhysicalReg dst, int mask, Alu op, PhysicalReg a, int swizzle,
                PhysicalReg b, int pattern, Modifier modifier = Modifier.None, Predicate predicate = Predicate.Always)
            {
                if (mask is < 1 or > 15 || (uint)swizzle > 0xfff || (uint)pattern > 4)
                {
                    throw new InvalidDataException("Invalid USSE write mask or swizzle");
                }
                if (op == Alu.Dot && (mask & (mask - 1)) != 0)
                {
                    throw new InvalidDataException("A USSE dot product requires a single destination lane.");
                }
                // Source 1 has four 3-bit lane selectors split over four fields.
                // Source 2 uses a compact pattern (xxxx .. wwww, or xyzw).
                ulong lanes = Bits(swizzle >> 10, 53) | Bits(swizzle >> 9 & 1, 50) |
                    Bits(swizzle >> 7 & 3, 34) | Bits(swizzle & 127, 15);
                return V32Nmad | Bits((int)predicate, 56) | lanes | Bits(pattern, 44) |
                    Bits(mask, 39) | Bits((int)modifier, 37) | Bits((int)op, 12) |
                    BankAt(dst, 32) | BankAt(a, 30) | BankAt(b, 28) |
                    Pair(dst.Index, 22) | Pair(a.Index, 6) | Pair(b.Index, 0);
            }

            internal static ulong Test(PhysicalReg a, PhysicalReg b, Comparison comparison)
            {
                // Sign test, zero test and combination mode on a - b.
                var (sign, zero, combine) = comparison switch
                {
                    Comparison.Less => (1, 2, 1),
                    Comparison.Greater => (2, 2, 1),
                    Comparison.LessEqual => (1, 1, 0),
                    Comparison.GreaterEqual => (2, 1, 0),
                    Comparison.Equal => (0, 1, 1),
                    Comparison.NotEqual => (0, 2, 1),
                    _ => throw new InvalidDataException("Unsupported USSE comparison")
                };
                return VTestSubtractP0 | Bits(sign, 42) | Bits(zero, 40) | Bits(combine, 39) |
                    BankAt(a, 30) | BankAt(b, 28) | Pair(a.Index, 7) | Pair(b.Index, 0);
            }

            internal static ulong Complex(ScalarOp op, PhysicalReg dst, int mask, PhysicalReg src, int component)
            {
                if ((uint)op > 3 || (uint)component > 3 || mask is not (1 or 2 or 4 or 8))
                {
                    throw new InvalidDataException("Invalid USSE complex operation or lane");
                }

                return VComp | Bits((int)op, 41) | Bits(component, 35) | BankAt(src, 30) |
                                BankAt(dst, 32) | Pair(dst.Index, 21) | Pair(src.Index, 7) | (uint)mask;
            }

            // VMOVC.F32 selects one pair at a time. The condition uses a
            // separate bank selector, with the low bit in the extension field.
            internal static ulong Conditional(PhysicalReg dst, int mask, PhysicalReg test, PhysicalReg yes, PhysicalReg no,
                Comparison comparison)
            {
                if (mask is not (1 or 3))
                {
                    throw new InvalidDataException("Invalid USSE conditional mask.");
                }

                int mode = comparison switch
                {
                    Comparison.Equal => 0,
                    Comparison.NotEqual => 1,
                    Comparison.Less => 2,
                    Comparison.LessEqual => 3,
                    _ => throw new InvalidDataException("Unsupported USSE zero test.")
                };
                return 0x3880452000000000UL | Bits(mode >> 1, 54) | Bits(mode & 1, 39) |
                    Bits((int)test.Bank & 1, 50) | Bits((int)test.Bank >> 1, 34) |
                    BankAt(dst, 32) | BankAt(yes, 30) | BankAt(no, 28) | Bits(mask, 24) |
                    Pair(dst.Index, 18) | Pair(test.Index, 12) | Pair(yes.Index, 6) | Pair(no.Index, 0);
            }

            // SMP src0 has a single bank bit when the extension is clear.
            // The TEMP destination is scalar-indexed, both sources use pairs.
            internal static ulong Sample(int temp, PhysicalReg coord, int sampler)
            {
                if (coord.Bank is not (Bank.Temp or Bank.Primary))
                {
                    throw new InvalidDataException("SMP requires TEMP or PA coordinates.");
                }

                return Sample2DF32 | Bits(coord.Bank == Bank.Primary ? 1 : 0, 34) |
                                    Bits((int)Bank.Secondary, 30) | Scalar(temp, 21) |
                                    Pair(coord.Index, 14) | Pair(sampler, 7);
            }

            // Convert two consecutive F32 pairs to one half4 fragment output.
            internal static ulong PackColor(PhysicalReg dst, PhysicalReg src) =>
                VPackF32ToF16 | BankAt(dst, 32) | BankAt(src, 30) | BankAt(src, 28) |
                Scalar(dst.Index, 21) | Pair(src.Index, 8) | Pair(src.Index + 2, 1);
        }
    }
}
