using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Buffers.Binary;

    // Sony 按钮/轴转换及 CRC32 规则来自 SDL 3.4.16 HIDAPI PS4/PS5 驱动。
    // 这里仅进行数据转换；输出报告由各协议驱动处理。许可见 licenses/components/SDL-Input/SDL-License.txt。
    internal static class SdlHidInput
    {
        internal static InputGamePadButtons Face(byte value)
        {
            InputGamePadButtons buttons = 0;
            if ((value & 1) != 0)
            {
                buttons |= InputGamePadButtons.A;
            }

            if ((value & 2) != 0)
            {
                buttons |= InputGamePadButtons.B;
            }

            if ((value & 4) != 0)
            {
                buttons |= InputGamePadButtons.X;
            }

            if ((value & 8) != 0)
            {
                buttons |= InputGamePadButtons.Y;
            }

            if ((value & 16) != 0)
            {
                buttons |= InputGamePadButtons.LeftShoulder;
            }

            if ((value & 32) != 0)
            {
                buttons |= InputGamePadButtons.RightShoulder;
            }

            return buttons;
        }

        internal static InputGamePadButtons Hat(int value) => value is >= 0 and < 8 ? DirectInputMapping.MapHat((uint)value * 4500) : 0;
        internal static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
        internal static float Signed16(ReadOnlySpan<byte> data, int offset) => SdlXInputDriver.Axis(BinaryPrimitives.ReadInt16LittleEndian(data[offset..]));
        internal static uint Crc32(byte header, ReadOnlySpan<byte> report)
        {
            uint crc = uint.MaxValue;
            Update(header);
            foreach (byte value in report)
            {
                Update(value);
            }

            return ~crc;
            void Update(byte value)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
                }
            }
        }

        internal static bool VerifyInputCrc(ReadOnlySpan<byte> report) => report.Length >= 4 && Crc32(0xA1, report[..^4]) == BinaryPrimitives.ReadUInt32LittleEndian(report[^4..]);
        internal static InputGamePadState SonyState(int id, ReadOnlySpan<byte> sticks, byte face, byte controls, byte leftTrigger, byte rightTrigger)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            if ((face & 0x10) != 0)
            {
                buttons |= InputGamePadButtons.X;
            }

            if ((face & 0x20) != 0)
            {
                buttons |= InputGamePadButtons.A;
            }

            if ((face & 0x40) != 0)
            {
                buttons |= InputGamePadButtons.B;
            }

            if ((face & 0x80) != 0)
            {
                buttons |= InputGamePadButtons.Y;
            }

            int hat = face & 15;
            if (hat < 8)
            {
                buttons |= DirectInputMapping.MapHat((uint)hat * 4500);
            }

            if ((controls & 0x40) != 0) buttons |= InputGamePadButtons.LeftStick;
            if ((controls & 0x80) != 0) buttons |= InputGamePadButtons.RightStick;
            if ((controls & 1) != 0)
            {
                buttons |= InputGamePadButtons.LeftShoulder;
            }

            if ((controls & 2) != 0)
            {
                buttons |= InputGamePadButtons.RightShoulder;
            }

            if ((controls & 0x10) != 0)
            {
                buttons |= InputGamePadButtons.Back;
            }

            if ((controls & 0x20) != 0)
            {
                buttons |= InputGamePadButtons.Start;
            }

            return new InputGamePadState(id, buttons, new InputPoint(Axis(sticks[0]), -Axis(sticks[1])), leftTrigger == 0 && (controls & 4) != 0 ? 1f : leftTrigger / 255f, rightTrigger == 0 && (controls & 8) != 0 ? 1f : rightTrigger / 255f, new InputPoint(Axis(sticks[2]), -Axis(sticks[3])));
        }

        private static float Axis(byte value)
        {
            int axis = value * 257 - 32768;
            return axis < 0 ? axis / 32768f : axis / 32767f;
        }
    }
}
