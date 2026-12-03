using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod;
using AwardRow = (byte Flags, long Points, byte Bonus);

public static class CoinAwardRules
{
#if NET11_0
    private const byte Bonus = 9;
#else
    private const byte Bonus = 6;
#endif
    private static AwardRow rules;

    public static void Initialize()
    {
        Span<byte> packed = CreatePackedRules();
        GC.Collect();
        Span<AwardRow> rows = MemoryMarshal.Cast<byte, AwardRow>(packed);
        int stride = packed.Length / 2;
        if (stride is not (12 or 16) || Unsafe.SizeOf<AwardRow>() != stride || packed.Length != 2 * stride ||
            IntPtr.Size != Unsafe.SizeOf<IntPtr>() || rows.Length != 2 ||
            packed[8] != 0x51 || packed[9] != 0x17 || rows[0].Points != 5 ||
            packed[stride + 8] != 0x52 || packed[stride + 9] != 0x18 || rows[1].Points != 10)
        {
            throw new InvalidOperationException("Packed coin award tuple has an unexpected layout after collection.");
        }

        packed[stride + 9] = Bonus;
        rules = rows[1];
        if (rules.Bonus != Bonus || rows[0].Bonus != 0x17)
        {
            throw new InvalidOperationException("Writing the second packed coin award must update only its bonus.");
        }
    }

    [ModCallback("score.award.v1")]
    public static int Award(int points) => (int)ModApi.Proceed()! + (points == rules.Points ? rules.Bonus : 0);

    private static Span<byte> CreatePackedRules()
    {
        AwardRow[] rows = [(0x51, 5, 0x17), (0x52, 10, 0x18)];
        return MemoryMarshal.Cast<AwardRow, byte>(rows.AsSpan());
    }
}
