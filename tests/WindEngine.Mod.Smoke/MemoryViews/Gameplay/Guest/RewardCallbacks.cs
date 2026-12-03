using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Mod;

public static class RewardCallbacks
{
#if CAST_REWARDS
    private static byte[]? packedTable;
    private static int pendingWord = -1;

    [ModCallback("rewards.cast")]
    public static int PackedRewards(int action, int value)
    {
        switch ((RewardAction)action)
        {
            case RewardAction.Queue:
                packedTable ??= LoadTable();
                ReadOnlySpan<byte> payload = packedTable.AsSpan(1);
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(payload);
                if (words.Length != 4)
                {
                    throw new InvalidOperationException("Expected two packed reward records and a trailing byte.");
                }
                pendingWord = words[0] == value ? 1 : words[2] == value ? 3 : -1;
                return 0;
            case RewardAction.Boost when pendingWord >= 0:
                Span<ushort> writable = MemoryMarshal.Cast<byte, ushort>(packedTable!.AsSpan(1));
                ushort boosted = checked((ushort)(writable[pendingWord] + value));
                writable[pendingWord] = boosted;
                int offset = 1 + pendingWord * sizeof(ushort);
                if (BinaryPrimitives.ReadUInt16LittleEndian(packedTable.AsSpan(offset)) != boosted || packedTable[9] != 0xA5)
                {
                    throw new InvalidOperationException("The boost did not update the packed record in place.");
                }
                return 0;
            case RewardAction.Collect when pendingWord >= 0:
                ReadOnlySpan<byte> current = packedTable!.AsSpan(1);
                int reward = MemoryMarshal.Cast<byte, ushort>(current)[pendingWord];
                pendingWord = -1;
                return reward;
            default:
                return 0;
        }
    }
#endif

#if MEMORY_REWARDS
    private static int[]? rewardTable;
    private static int pendingSlot;
    private static Memory<int> pendingReward;
    private static ReadOnlyMemory<int> rewardPreview;

    [ModCallback("rewards.memory")]
    public static int QueuedRewards(int action, int value)
    {
        switch ((RewardAction)action)
        {
            case RewardAction.Queue:
                rewardTable ??= UnpackTable();
                pendingSlot = rewardTable[0] == value ? 1 : rewardTable[2] == value ? 3 : -1;
                if (pendingSlot >= 0)
                {
                    Memory<int> rows = rewardTable.AsMemory();
                    pendingReward = rows.Slice(pendingSlot, 1);
                    ReadOnlyMemory<int> readOnlyRows = rows;
                    rewardPreview = readOnlyRows.Slice(pendingSlot, 1);
                }
                return 0;
            case RewardAction.Boost when !pendingReward.IsEmpty:
                // The pending reward earns the boost and the quest table adds its one-point loyalty bonus.
                int boosted = pendingReward.Span[0] + value - 1;
                pendingReward.Span[0] = boosted;
                if (rewardTable![pendingSlot] != boosted || rewardPreview.Span[0] != boosted)
                {
                    throw new InvalidOperationException("The retained views lost their shared backing array.");
                }
                rewardTable[pendingSlot]++;
                return 0;
            case RewardAction.Collect when !rewardPreview.IsEmpty:
                int reward = rewardPreview.Span[0];
                pendingReward = default;
                rewardPreview = default;
                return reward;
            default:
                return 0;
        }
    }

    private static int[] UnpackTable()
    {
        byte[] bytes = LoadTable();
        return
        [
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1)),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(3)),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(5)),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(7))
        ];
    }
#endif

    private static byte[] LoadTable()
    {
        byte[] bytes = File.ReadAllBytes("rewards.bin");
        if (bytes.Length != 10 || bytes[0] != 2 || bytes[9] != 0xA5)
        {
            throw new InvalidOperationException("Invalid reward table.");
        }
        return bytes;
    }
}
