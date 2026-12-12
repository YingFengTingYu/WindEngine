namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;

    // SDL 3.4.16 EncodeRumbleHighAmplitude/LowAmplitude 的量化阈值与常用频率。
    // 高/低频段共同驱动每个 HD Rumble 执行器；不是左右两个马达的幅度字段。
    internal static class SdlSwitchRumble
    {
        private static readonly ushort[] levels = [0, 514, 775, 921, 1096, 1303, 1550, 1843, 2192, 2606, 3100, 3686, 4383, 5213, 6199, 7372, 7698, 8039, 8395, 8767, 9155, 9560, 9984, 10426, 10887, 11369, 11873, 12398, 12947, 13520, 14119, 14744, 15067, 15397, 15734, 16079, 16431, 16790, 17158, 17534, 17918, 18310, 18711, 19121, 19540, 19967, 20405, 20851, 21308, 21775, 22251, 22739, 23236, 23745, 24265, 24797, 25340, 25894, 26462, 27041, 27633, 28238, 28856, 29488, 30134, 30794, 31468, 32157, 32861, 33581, 34316, 35068, 35836, 36620, 37422, 38242, 39079, 39935, 40809, 41703, 42616, 43549, 44503, 45477, 46473, 47491, 48531, 49593, 50679, 51789, 52923, 54082, 55266, 56476, 57713, 58977, 60268, 61588, 62936, 64315, 65535];
        internal static void Encode(Span<byte> destination, ushort low, ushort high)
        {
            if (destination.Length < 4)
            {
                throw new ArgumentException("A Switch actuator requires four bytes.");
            }

            if (low == 0 && high == 0)
            {
                destination[0] = 0;
                destination[1] = 1;
                destination[2] = 0x40;
                destination[3] = 0x40;
                return;
            }

            int highIndex = Quantize(high);
            int lowIndex = Quantize(low);
            destination[0] = 0x74;
            destination[1] = (byte)(highIndex * 2);
            destination[2] = (byte)(0x3D | ((lowIndex & 1) != 0 ? 0x80 : 0));
            destination[3] = (byte)(0x40 + lowIndex / 2);
        }

        private static int Quantize(ushort amplitude)
        {
            for (int i = 0; i < levels.Length; i++)
            {
                if (amplitude <= levels[i])
                {
                    return i;
                }
            }

            return levels.Length - 1;
        }
    }
}
