using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using WindEngine;

    // C# 改写 SDL 3.4.16 SDL_hidapi_steam_hori.c 的基本输入部分；许可见 SDL-Input。
    internal sealed class SteamHoriHidGamepad(IWindowsHidTransport transport, bool bluetooth) : WindowsHidGamepad(transport)
    {
        private string serial;
        internal override string Name => "Wireless HORIPAD For Steam";
        internal override string ProtocolSerial => this.serial;
        protected override bool ReportsOnlyChanges => true;

        internal static bool Supports(ushort vendor, ushort product) => vendor == 0x0F0D && product is 0x01AB or 0x0196;
        internal override bool TryDecode(ReadOnlySpan<byte> data, int id, out InputGamePadState state)
        {
            state = default;
            if (data.Length < 10 || data[0] is not (0 or 7))
            {
                return false;
            }

            InputGamePadButtons buttons = SdlHidInput.Hat(data[5] & 15);
            if ((data[5] & 16) != 0)
            {
                buttons |= InputGamePadButtons.A;
            }

            if ((data[5] & 32) != 0)
            {
                buttons |= InputGamePadButtons.B;
            }

            if ((data[5] & 128) != 0)
            {
                buttons |= InputGamePadButtons.X;
            }

            if ((data[6] & 1) != 0)
            {
                buttons |= InputGamePadButtons.Y;
            }

            if ((data[7] & 2) != 0) buttons |= InputGamePadButtons.LeftStick;
            if ((data[7] & 4) != 0) buttons |= InputGamePadButtons.RightStick;
            if ((data[6] & 4) != 0)
            {
                buttons |= InputGamePadButtons.LeftShoulder;
            }

            if ((data[6] & 8) != 0)
            {
                buttons |= InputGamePadButtons.RightShoulder;
            }

            if ((data[6] & 64) != 0)
            {
                buttons |= InputGamePadButtons.Back;
            }

            if ((data[6] & 128) != 0)
            {
                buttons |= InputGamePadButtons.Start;
            }

            if (!bluetooth && this.serial == null && data.Length >= 44)
            {
                this.serial = Convert.ToHexString(data.Slice(38, 6));
            }

            state = new(id, buttons, new(Axis(data[1]), -Axis(data[2])), data[9] / 255f, data[8] / 255f, new(Axis(data[3]), -Axis(data[4])));
            return true;
        }

        private static float Axis(byte value) => value == 128 ? 0 : (value * 257 - 32768) / (value < 128 ? 32768f : 32767f);
    }
}
