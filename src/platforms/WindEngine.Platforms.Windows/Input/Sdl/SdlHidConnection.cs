namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using System;
    using System.Text;

    // SDL 的 USB 优先策略推广到提供可靠身份的专用协议，不用型号/名称代替物理身份。
    internal sealed record SdlHidConnection(string Family, ushort Vendor, string Serial, WindowsHidBus Bus, bool Receiver)
    {
        internal bool CanScanForWired => Serial.Length > 0 && (Bus == WindowsHidBus.Bluetooth || Receiver);

        internal bool CanReplaceWith(SdlHidConnection candidate) => CanScanForWired && candidate != null && candidate.Bus == WindowsHidBus.Usb && !candidate.Receiver && Family == candidate.Family && Vendor == candidate.Vendor && Serial == candidate.Serial;
        internal static string NormalizeSerial(string serial)
        {
            if (string.IsNullOrWhiteSpace(serial) || serial.Length > 128)
            {
                return string.Empty;
            }

            serial = serial.Trim().ToUpperInvariant();
            StringBuilder hex = new();
            bool allHex = true;
            foreach (char c in serial)
            {
                if (c < 32 || c > 126)
                {
                    return string.Empty;
                }

                if (c is ':' or '-')
                {
                    continue;
                }

                if (!char.IsAsciiHexDigit(c))
                {
                    allHex = false;
                }

                hex.Append(c);
            }

            if (allHex)
            {
                string value = hex.ToString();
                if (value.Length < 8 || value.Trim('0').Length == 0 || value.Trim('F').Length == 0)
                {
                    return string.Empty;
                }

                return value;
            }

            return serial.Length >= 4 ? serial : string.Empty;
        }
    }
}
