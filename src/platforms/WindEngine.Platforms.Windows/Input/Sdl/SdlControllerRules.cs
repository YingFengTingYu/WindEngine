namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;

    // 固定 SDL 3.4.16 的输入相关例外；不通过品牌名猜测协议。
    internal static class SdlControllerRules
    {
        internal static SwitchControllerKind? JoyConKind(ushort vendor, ushort product, string path)
        {
            if (vendor != 0x057E)
            {
                return null;
            }

            if (product == 0x2006)
            {
                return SwitchControllerKind.JoyConLeft;
            }

            if (product == 0x2007)
            {
                return SwitchControllerKind.JoyConRight;
            }

            if (product != 0x200E || path == null)
            {
                return null;
            }

            // SDL CalculateControllerType：充电握把接口 1 为左侧，接口 0 为右侧。
            // Windows HID 复合设备路径包含 USB 接口 MI 编号；未知接口不按名称猜测左右。
            if (path.Contains("&mi_01#", System.StringComparison.OrdinalIgnoreCase) || path.Contains("&mi_01&", System.StringComparison.OrdinalIgnoreCase))
            {
                return SwitchControllerKind.JoyConLeft;
            }

            if (path.Contains("&mi_00#", System.StringComparison.OrdinalIgnoreCase) || path.Contains("&mi_00&", System.StringComparison.OrdinalIgnoreCase))
            {
                return SwitchControllerKind.JoyConRight;
            }

            return null;
        }

        // SDL Switch 驱动只接管 Pro 分类；Switch 2 Pro 使用独立协议。
        internal static bool IsSwitchProCandidate(ushort vendor, ushort product, SdlControllerType family) => family == SdlControllerType.SwitchProController && !(vendor == 0x057E && product == 0x2069);
        // SDL_hidapi_switch.c：同 VID/PID 的 HORI 有线接口不能通信，由产品名区别于蓝牙。
        internal static bool IsUnsupportedSwitchUsb(ushort vendor, ushort product, string name) => vendor == 0x0F0D && product == 0x00F6 && string.Equals(name, "HORI Wireless Switch Pad", StringComparison.Ordinal);
        // SDL_joystick.c initial_gamecube_devices 与 SwitchInputOnly 分类表的交集。
        internal static bool InputOnlyUsesLabels(ushort vendor, ushort product) => (vendor == 0x0E6F && product == 0x0185) || (vendor == 0x20D6 && product == 0xA711);
        internal static bool SupportsSonyDetection(ushort vendor, ushort product, SdlControllerType family)
        {
            // SDL_hidapijoystick.c：已知其他协议不能探测，否则 HORIPAD 等设备可能挂起。
            if (family is not (SdlControllerType.Unknown or SdlControllerType.UnknownNonSteamController))
            {
                return false;
            }

            if (vendor == 0x0738 && product == 0x2218)
            {
                return false;
            }

            // 不泛化 Logitech/Razer/Thrustmaster，只允许其明确分类为 PS4/PS5 的型号。
            return vendor is 0x3651 or 0x0079 or 0x1B1C or 0x0F0D or 0x0738 or 0x33DF or 0x146B or 0x3285 or 0x0E6F or 0x24C6 or 0x20D6 or 0x2C22 or 0x3958 or 0x2563 or 0x20BC or 0x0C12 or 0x7545;
        }

        internal static bool IsSonyCandidate(ushort vendor, ushort product, SdlControllerType family) => !(vendor == 0x358A && product == 0x0304) && (family is SdlControllerType.PS4Controller or SdlControllerType.PS5Controller || SupportsSonyDetection(vendor, product, family));
    }
}
