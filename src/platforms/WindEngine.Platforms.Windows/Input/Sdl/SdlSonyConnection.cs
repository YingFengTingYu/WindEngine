namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;
    using System.Globalization;

    // SDL PS4 ReadWiredSerial / PS5 InitDevice 的序列号规则，服务于同一手柄的 USB 优先选择。
    internal sealed record SdlSonyConnection(ushort Vendor, bool DualSense, bool Receiver, WindowsHidBus Bus, ulong Address)
    {
        internal bool CanScanForUsb => !Receiver && Bus == WindowsHidBus.Bluetooth && Address != 0;

        internal bool CanReplaceWith(SdlSonyConnection candidate) => CanScanForUsb && candidate != null && !candidate.Receiver && candidate.Bus == WindowsHidBus.Usb && candidate.Vendor == Vendor && candidate.DualSense == DualSense && candidate.Address == Address;
        internal static SdlSonyConnection Read(ushort vendor, SdlSonyDeviceProfile profile, WindowsHidBus bus, string serial, IWindowsHidFeatureTransport transport)
        {
            ulong address = ParseSerial(serial);
            // 读取原装蓝牙的序列号 Feature 可能开启增强报告，不为去重切换其输入模式。
            // 接收器的地址可能随配对对象变化，不能把适配器身份当作固定的手柄身份。
            if (profile.OriginalSony && !profile.Receiver && bus == WindowsHidBus.Usb)
            {
                Span<byte> data = stackalloc byte[64];
                data.Clear();
                byte reportId = profile.DualSense ? (byte)0x09 : (byte)0x12;
                data[0] = reportId;
                int count = transport.GetFeature(data);
                if (count >= 7 && count <= data.Length && data[0] == reportId)
                {
                    ulong wired = 0;
                    for (int i = 6; i >= 1; i--)
                    {
                        wired = (wired << 8) | data[i];
                    }

                    if (ValidAddress(wired))
                    {
                        address = wired;
                    }
                }
            }

            return new SdlSonyConnection(vendor, profile.DualSense, profile.Receiver, bus, address);
        }

        internal static ulong ParseSerial(string serial)
        {
            if (serial == null || serial.Length != 12)
            {
                return 0;
            }

            foreach (char value in serial)
            {
                if (!char.IsAsciiHexDigit(value))
                {
                    return 0;
                }
            }

            return ulong.TryParse(serial, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong address) && ValidAddress(address) ? address : 0;
        }

        private static bool ValidAddress(ulong address) => address != 0 && address != 0xFFFFFFFFFFFF;
    }
}
