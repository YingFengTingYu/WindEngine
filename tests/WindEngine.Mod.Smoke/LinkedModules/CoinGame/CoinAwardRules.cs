using System;
using System.Numerics;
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
    private static BigInteger wideScore;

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
#if QUEUED_AWARDS
        CoinAwardQueue.Reset(rules);
#endif
    }

    [ModCallback("score.award.v1")]
    public static int Award(int points)
    {
        int score = (int)ModApi.Proceed()!;
#if QUEUED_AWARDS
        int award = CoinAwardQueue.Collect(points, score);
#else
        int award = score + (points == rules.Points ? rules.Bonus : 0);
#endif
        wideScore = (wideScore << 1) + (new BigInteger(award) << 136) + award;
        return award;
    }

    [ModCallback("score.label")]
    public static string Checkpoint(string saved)
    {
        if (saved.Length != 0)
        {
            byte[] checkpoint = new byte[saved.Length / 2];
            for (int i = 0; i < checkpoint.Length; i++)
            {
                checkpoint[i] = (byte)((HexDigit(saved[2 * i]) << 4) | HexDigit(saved[2 * i + 1]));
            }
            wideScore = new BigInteger(checkpoint, isUnsigned: true, isBigEndian: true);
        }
        return Convert.ToHexString(wideScore.ToByteArray(isUnsigned: true, isBigEndian: true));
    }

    private static int HexDigit(char value) => value switch
    {
        >= '0' and <= '9' => value - '0',
        >= 'A' and <= 'F' => value - 'A' + 10,
        _ => throw new FormatException("Invalid score checkpoint.")
    };

    private static Span<byte> CreatePackedRules()
    {
        AwardRow[] rows = [(0x51, 5, 0x17), (0x52, 10, 0x18)];
        return MemoryMarshal.Cast<AwardRow, byte>(rows.AsSpan());
    }
}
