#nullable enable annotations
using System;
using System.Globalization;

namespace WindEngine.Input
{
    /// <summary>按按钮素材前四格统一逻辑 A/B/X/Y；平台先完成原始协议和握持方向转换。</summary>
    public static class GamepadButtonMapping
    {
        public static InputGamePadType Classify(string? name, int vendor = 0, int product = 0)
        {
            // 虚拟 Xbox 来源按它实际暴露的布局显示，不猜测背后的实体手柄。
            if (Contains("Xbox") || Contains("XInput"))
            {
                return InputGamePadType.Xbox;
            }

            if (IsNintendoLayout(name, vendor, product))
            {
                if (Contains("pair") || Contains("combined") || Contains("(L)") && Contains("(R)"))
                {
                    return InputGamePadType.Switch;
                }

                return GetJoyConSide(name, vendor, product) switch
                {
                    1 => InputGamePadType.JoyConLeft,
                    2 => InputGamePadType.JoyConRight,
                    _ => InputGamePadType.Switch
                };
            }

            if (vendor == 0x28DE || Contains("Steam"))
            {
                return InputGamePadType.Steam;
            }

            if (vendor == 0x054C || Contains("PlayStation") || Contains("DualShock") || Contains("DualSense") || Contains("PS3") || Contains("PS4") || Contains("PS5"))
            {
                return InputGamePadType.PlayStation;
            }

            return InputGamePadType.Xbox;
            bool Contains(string value) => name?.Contains(value, StringComparison.OrdinalIgnoreCase) == true;
        }

        public static InputGamePadType ClassifySdl(string? name, string? guid)
        {
            ReadSdlIds(guid, out int vendor, out int product);
            return Classify(name, vendor, product);
        }

        // Xbox: A/B/X/Y；PlayStation: ×/○/□/△；Switch: A/B/Y/X；单 Joy-Con: 右/下/左/上。
        public static InputGamePadButtons FromPositions(InputGamePadButtons buttons, bool nintendoLayout)
        {
            return nintendoLayout ? Swap(buttons, InputGamePadButtons.A, InputGamePadButtons.B) : buttons;
        }

        public static InputGamePadButtons FromNintendoLabels(InputGamePadButtons buttons)
        {
            return Swap(buttons, InputGamePadButtons.X, InputGamePadButtons.Y);
        }

        /// <summary>仅识别有依据的 Nintendo 布局；虚拟 Xbox 设备保留其上报布局。</summary>
        public static bool IsNintendoLayout(string? name, int vendor = 0, int product = 0, bool knownNintendoFamily = false)
        {
            if (!string.IsNullOrEmpty(name) && (name.Contains("Xbox", StringComparison.OrdinalIgnoreCase) || name.Contains("XInput", StringComparison.OrdinalIgnoreCase) || name.Contains("NES Controller", StringComparison.OrdinalIgnoreCase) || name.Contains("HVC Controller", StringComparison.OrdinalIgnoreCase) || name.Contains("N64 Controller", StringComparison.OrdinalIgnoreCase) || name.Contains("GameCube", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if (knownNintendoFamily || vendor == 0x057E && product is 0x2006 or 0x2007 or 0x2009 or 0x200E or 0x2066 or 0x2067 or 0x2069)
            {
                return true;
            }

            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            return name.Contains("Nintendo Switch", StringComparison.OrdinalIgnoreCase) || name.Contains("Switch Pro", StringComparison.OrdinalIgnoreCase) || name.Contains("Joy-Con", StringComparison.OrdinalIgnoreCase) || name.Contains("JoyCon", StringComparison.OrdinalIgnoreCase) || name.Equals("Pro Controller", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsNintendoSdlLayout(string? name, string? guid)
        {
            ReadSdlIds(guid, out int vendor, out int product);
            return IsNintendoLayout(name, vendor, product);
        }

        private static void ReadSdlIds(string? guid, out int vendor, out int product)
        {
            vendor = 0;
            product = 0;
            if (guid != null && guid.Length == 32 && ushort.TryParse(guid.AsSpan(8, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort rawVendor) && ushort.TryParse(guid.AsSpan(16, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort rawProduct))
            {
                vendor = (rawVendor >> 8) | ((rawVendor & 255) << 8);
                product = (rawProduct >> 8) | ((rawProduct & 255) << 8);
            }
        }

        // 0 为完整/未知手柄，1 为左单只，2 为右单只；组合名称不能误判成单只。
        public static int GetJoyConSide(string? name, int vendor = 0, int product = 0)
        {
            if (!IsNintendoLayout(name, vendor, product))
            {
                return 0;
            }

            if (vendor == 0x057E)
            {
                if (product is 0x2006 or 0x2067)
                {
                    return 1;
                }

                if (product is 0x2007 or 0x2066)
                {
                    return 2;
                }
            }

            if (string.IsNullOrEmpty(name))
            {
                return 0;
            }

            if (name.Contains("(L)", StringComparison.OrdinalIgnoreCase))
            {
                return 1;
            }

            if (name.Contains("(R)", StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }

            return 0;
        }

        /// <summary>输入为未旋转的 Nintendo 字母/方向键，输出为素材约定的横握单只手柄。</summary>
        public static InputGamePadState FromNintendoJoyCon(InputGamePadState input, bool isLeft, bool sl, bool sr)
        {
            InputGamePadButtons buttons = InputGamePadButtons.None;
            if (isLeft)
            {
                Map(InputGamePadButtons.DPadDown, InputGamePadButtons.A);
                Map(InputGamePadButtons.DPadLeft, InputGamePadButtons.B);
                Map(InputGamePadButtons.DPadUp, InputGamePadButtons.X);
                Map(InputGamePadButtons.DPadRight, InputGamePadButtons.Y);
                Map(InputGamePadButtons.Back, InputGamePadButtons.Start);
            }
            else
            {
                Map(InputGamePadButtons.X, InputGamePadButtons.A);
                Map(InputGamePadButtons.A, InputGamePadButtons.B);
                Map(InputGamePadButtons.B, InputGamePadButtons.X);
                Map(InputGamePadButtons.Y, InputGamePadButtons.Y);
                Map(InputGamePadButtons.Start, InputGamePadButtons.Start);
            }

            Map(isLeft ? InputGamePadButtons.LeftStick : InputGamePadButtons.RightStick, InputGamePadButtons.LeftStick);

            if (sl)
            {
                buttons |= InputGamePadButtons.LeftShoulder;
            }

            if (sr)
            {
                buttons |= InputGamePadButtons.RightShoulder;
            }

            InputPoint stick = isLeft ? new(-input.LeftStick.Y, input.LeftStick.X) : new(input.RightStick.Y, -input.RightStick.X);
            InputGamePadButtons outerShoulder = isLeft ? InputGamePadButtons.LeftShoulder : InputGamePadButtons.RightShoulder;
            return new InputGamePadState(input.DeviceId, buttons, stick, (input.Buttons & outerShoulder) != 0 ? 1f : 0f, isLeft ? input.LeftTrigger : input.RightTrigger)
            {
                Type = isLeft ? InputGamePadType.JoyConLeft : InputGamePadType.JoyConRight
            };
            void Map(InputGamePadButtons from, InputGamePadButtons to)
            {
                if ((input.Buttons & from) != 0)
                {
                    buttons |= to;
                }
            }
        }

        private static InputGamePadButtons Swap(InputGamePadButtons buttons, InputGamePadButtons first, InputGamePadButtons second)
        {
            return (buttons & ~(first | second)) | ((buttons & first) != 0 ? second : 0) | ((buttons & second) != 0 ? first : 0);
        }
    }
}
