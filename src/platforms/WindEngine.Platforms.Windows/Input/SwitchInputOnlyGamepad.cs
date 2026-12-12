using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;

    // SDL 3.4.16 SDL_hidapi_switch.c: HandleInputOnlyControllerState / RemapButton。
    // 许可见 licenses/components/SDL-Input。仅接收输入，不发送 Pro 握手、SPI 或其他输出命令。
    internal sealed class SwitchInputOnlyGamepad : WindowsHidGamepad
    {
        private readonly bool useLabels;
        internal override string Name => "Switch InputOnly HID";
        protected override bool ReportsOnlyChanges => true;

        internal SwitchInputOnlyGamepad(IWindowsHidTransport transport, bool useLabels) : base(transport)
        {
            this.useLabels = useLabels;
        }

        internal override bool TryDecode(ReadOnlySpan<byte> report, int id, out InputGamePadState state)
        {
            state = default;
            if (report.Length < 7)
            {
                return false;
            }

            byte face = (byte)(report[0] & 15);
            if (this.useLabels)
            {
                face = (byte)(((face & 2) << 1) | ((face & 4) >> 1) | ((face & 1) << 3) | ((face & 8) >> 3));
            }

            byte controls = (byte)(((report[0] >> 4) & 3) | ((report[1] & 3) << 4));
            state = SdlHidInput.SonyState(id, report[3..], (byte)((face << 4) | (report[2] < 8 ? report[2] : 8)), controls, (report[0] & 0x40) != 0 ? (byte)255 : (byte)0, (report[0] & 0x80) != 0 ? (byte)255 : (byte)0);
            return true;
        }
    }
}
