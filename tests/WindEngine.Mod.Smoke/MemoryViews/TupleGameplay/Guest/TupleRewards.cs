using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod;
using RewardRow = (byte Flags, long Quest, byte Reward);

public static class TupleRewards
{
    // CoreCLR places the long first, then the two bytes. The trailing padding is architecture-dependent.
    private const int FlagsOffset = 8;
    private const int RewardOffset = 9;
    private static RewardRow[]? rows;
    private static int pendingRow = -1;

    [ModCallback("rewards.cast")]
    public static int OnReward(int action, int value)
    {
        switch ((RewardAction)action)
        {
            case RewardAction.Queue:
                rows ??= LoadRows();
                ReadOnlySpan<RewardRow> batch = rows;
                ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<RewardRow, byte>(batch);
                int stride = Unsafe.SizeOf<RewardRow>();
                CheckRows(batch, bytes, stride);
                pendingRow = -1;
                for (int i = 0; i < batch.Length; i++)
                {
                    if (BinaryPrimitives.ReadInt64LittleEndian(bytes.Slice(i * stride)) == value)
                    {
                        pendingRow = i;
                        break;
                    }
                }
                return 0;

            case RewardAction.Boost when pendingRow >= 0:
                Span<RewardRow> writable = rows.AsSpan();
                Span<byte> packed = MemoryMarshal.Cast<RewardRow, byte>(writable);
                int rowSize = Unsafe.SizeOf<RewardRow>();
                int offset = pendingRow * rowSize + RewardOffset;
                ref byte first = ref MemoryMarshal.GetArrayDataReference((Array)rows!);
                ref byte reward = ref Unsafe.Add(ref first, offset);
                if (!Unsafe.AreSame(ref reward, ref packed[offset]))
                {
                    throw new InvalidOperationException("The tuple byte views do not alias the same reward.");
                }
                byte boosted = checked((byte)(reward + value));
                reward = boosted;
                if (rows![pendingRow].Reward != boosted)
                {
                    throw new InvalidOperationException("Tuple reward did not observe the byte-view write.");
                }
                // Mark the boosted quest through the typed view and check the byte view again.
                rows[pendingRow].Flags |= 0x80;
                CheckRows(writable, packed, rowSize);
                return 0;

            case RewardAction.Collect when pendingRow >= 0:
                int earned = rows![pendingRow].Reward;
                pendingRow = -1;
                return earned;

            default:
                return 0;
        }
    }

    private static RewardRow[] LoadRows()
    {
        byte[] table = File.ReadAllBytes("rewards.bin");
        if (table.Length != 10 || table[0] != 2 || table[9] != 0xA5)
        {
            throw new InvalidOperationException("Invalid reward table.");
        }

        var batch = new RewardRow[table[0]];
        for (int i = 0; i < batch.Length; i++)
        {
            int offset = 1 + i * 4;
            batch[i].Quest = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(offset));
            batch[i].Reward = checked((byte)BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(offset + 2)));
            batch[i].Flags = (byte)(i + 1);
        }
        return batch;
    }

    private static void CheckRows(ReadOnlySpan<RewardRow> batch, ReadOnlySpan<byte> bytes, int stride)
    {
        if (stride is not (12 or 16) || bytes.Length != batch.Length * stride)
        {
            throw new InvalidOperationException("Tuple reward batch has an unexpected stride.");
        }
        for (int i = 0; i < batch.Length; i++)
        {
            var row = batch[i];
            ReadOnlySpan<byte> packed = bytes.Slice(i * stride, stride);
            if (BinaryPrimitives.ReadInt64LittleEndian(packed) != row.Quest ||
                packed[RewardOffset] != row.Reward ||
                packed[FlagsOffset] != row.Flags)
            {
                throw new InvalidOperationException("Tuple reward bytes did not match the typed fields.");
            }
        }
    }
}
