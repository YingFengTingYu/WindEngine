using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;

    // PS4/PS5 和 Switch Pro 的按钮关系参考 SDL release-3.4.16 的 DirectInput 映射。
    // https://github.com/libsdl-org/SDL/blob/release-3.4.16/src/joystick/SDL_gamepad_db.h
    // 这是基于上游映射的独立 C# 状态转换实现，不是 SDL 原始源码。上游许可如下。
    /*
  Simple DirectMedia Layer
  Copyright (C) 1997-2026 Sam Lantinga <slouken@libsdl.org>

  This software is provided 'as-is', without any express or implied
  warranty. In no event will the authors be held liable for any damages
  arising from the use of this software.

  Permission is granted to anyone to use this software for any purpose,
  including commercial applications, and to alter it and redistribute it
  freely, subject to the following restrictions:
  1. The origin of this software must not be misrepresented; you must not
     claim that you wrote the original software. If you use this software
     in a product, an acknowledgment in the product documentation would be
     appreciated but is not required.
  2. Altered source versions must be plainly marked as such, and must not be
     misrepresented as being the original software.
  3. This notice may not be removed or altered from any source distribution.
*/
    internal sealed unsafe class DirectInputMapping
    {
        internal readonly record struct Axis(int Offset, int Minimum, int Maximum);
        private readonly Axis[] axes;
        private readonly int[] buttonOffsets;
        private readonly int hatMask;
        private readonly InputGamePadType type;
        private readonly bool sony;
        private readonly bool nintendo;
        private readonly int back;
        private readonly int start;
        private readonly bool digitalTriggers;
        private readonly SdlGamepadMapping sdlMapping;
        internal DirectInputMapping(ushort vendor, ushort product, Axis[] axes, int[] buttonOffsets, int hatMask, string deviceName = "", ushort nameCrc = 0)
        {
            this.axes = axes;
            this.buttonOffsets = buttonOffsets;
            this.hatMask = hatMask;
            this.sony = vendor == 0x054C && product is 0x05C4 or 0x09CC or 0x0BA0 or 0x0CE6 or 0x0DF2;
            bool switchPro = vendor == 0x057E && product == 0x2009;
            SdlControllerType family = SdlControllerDatabase.Classify(vendor, product);
            this.nintendo = GamepadButtonMapping.IsNintendoLayout(deviceName, vendor, product, family is SdlControllerType.SwitchProController or SdlControllerType.SwitchInputOnlyController or SdlControllerType.SwitchJoyConLeft or SdlControllerType.SwitchJoyConRight or SdlControllerType.SwitchJoyConPair);
            this.type = family switch
            {
                SdlControllerType.PS3Controller or SdlControllerType.PS4Controller or SdlControllerType.PS5Controller => InputGamePadType.PlayStation,
                SdlControllerType.SteamController or SdlControllerType.SteamControllerV2 or SdlControllerType.SteamControllerNeptune or SdlControllerType.SteamControllerTriton => InputGamePadType.Steam,
                SdlControllerType.SwitchJoyConLeft => InputGamePadType.JoyConLeft,
                SdlControllerType.SwitchJoyConRight => InputGamePadType.JoyConRight,
                SdlControllerType.SwitchProController or SdlControllerType.SwitchInputOnlyController or SdlControllerType.SwitchJoyConPair => InputGamePadType.Switch,
                _ => GamepadButtonMapping.Classify(deviceName, vendor, product)
            };
            bool hasTenButtons = buttonOffsets.Length >= 10;
            this.back = this.sony || switchPro || hasTenButtons ? 8 : 6;
            this.start = this.sony || switchPro || hasTenButtons ? 9 : 7;
            this.digitalTriggers = this.back == 8;
            this.sdlMapping = SdlGamepadMapping.Find(vendor, product, deviceName, nameCrc, SdlGamepadMapping.LoadOverrides());
            Name = this.sdlMapping?.Name ?? (this.sony ? "PlayStation fallback" : switchPro ? "Switch Pro fallback" : "Generic DirectInput");
        }

        internal string Name { get; }

        internal InputGamePadState Convert(int deviceId, DirectInputNative.JoystickState* state)
        {
            if (this.sdlMapping != null)
            {
                Span<int> rawAxes = stackalloc int[this.axes.Length];
                for (int i = 0; i < this.axes.Length; i++)
                {
                    Axis axis = this.axes[i];
                    rawAxes[i] = (int)Math.Clamp(((double)state->Axes[axis.Offset] - axis.Minimum) * 65535 / ((double)axis.Maximum - axis.Minimum) - 32768, -32768, 32767);
                }

                Span<byte> rawButtons = stackalloc byte[this.buttonOffsets.Length];
                for (int i = 0; i < this.buttonOffsets.Length; i++)
                {
                    rawButtons[i] = (byte)(state->Buttons[this.buttonOffsets[i]] >> 7);
                }

                Span<byte> rawHats = stackalloc byte[4];
                int hatCount = 0;
                for (int i = 0; i < 4; i++)
                {
                    if ((this.hatMask & (1 << i)) != 0)
                    {
                        InputGamePadButtons hat = MapHat(state->Hats[i]);
                        rawHats[hatCount++] = (byte)(((hat & InputGamePadButtons.DPadUp) != 0 ? 1 : 0) | ((hat & InputGamePadButtons.DPadRight) != 0 ? 2 : 0) | ((hat & InputGamePadButtons.DPadDown) != 0 ? 4 : 0) | ((hat & InputGamePadButtons.DPadLeft) != 0 ? 8 : 0));
                    }
                }

                InputGamePadState mapped = this.sdlMapping.Convert(deviceId, rawAxes, rawButtons, rawHats[..hatCount]);
                return mapped with
                {
                    Buttons = GamepadButtonMapping.FromPositions(mapped.Buttons, this.nintendo),
                    Type = this.type
                };
            }

            InputGamePadButtons buttons = InputGamePadButtons.None;
            AddButton(this.sony ? 1 : 0, InputGamePadButtons.A);
            AddButton(this.sony ? 2 : 1, InputGamePadButtons.B);
            AddButton(this.sony ? 0 : 2, InputGamePadButtons.X);
            AddButton(3, InputGamePadButtons.Y);
            AddButton(4, InputGamePadButtons.LeftShoulder);
            AddButton(5, InputGamePadButtons.RightShoulder);
            AddButton(this.start + 1, InputGamePadButtons.LeftStick);
            AddButton(this.start + 2, InputGamePadButtons.RightStick);
            AddButton(this.back, InputGamePadButtons.Back);
            AddButton(this.start, InputGamePadButtons.Start);
            for (int i = 0; i < 4; i++)
            {
                if ((this.hatMask & (1 << i)) != 0)
                {
                    buttons |= MapHat(state->Hats[i]);
                }
            }

            // DirectInput 的轴列表按 DIJOYSTATE 偏移压紧，与 SDL 的 Windows 轴顺序一致。
            // 常见四轴手柄为 X/Y/Z/Rz；Sony 六轴为 X/Y/Z/Rx/Ry/Rz，Rx/Ry 是扳机。
            float rightX = ReadAxis(2);
            float rightY = ReadAxis(this.axes.Length >= 6 ? 5 : 3);
            bool analogTriggers = this.sony && this.axes.Length >= 6;
            float leftTrigger = analogTriggers ? (ReadAxis(3) + 1f) * 0.5f : 0f;
            float rightTrigger = analogTriggers ? (ReadAxis(4) + 1f) * 0.5f : 0f;
            if (this.digitalTriggers && !analogTriggers)
            {
                leftTrigger = Math.Max(leftTrigger, IsPressed(6) ? 1f : 0f);
                rightTrigger = Math.Max(rightTrigger, IsPressed(7) ? 1f : 0f);
            }

            return new InputGamePadState(deviceId, GamepadButtonMapping.FromPositions(buttons, this.nintendo), new InputPoint(ReadAxis(0), -ReadAxis(1)), leftTrigger, rightTrigger, new InputPoint(rightX, -rightY))
            {
                Type = this.type
            };
            bool IsPressed(int index) => (uint)index < (uint)this.buttonOffsets.Length && (state->Buttons[this.buttonOffsets[index]] & 0x80) != 0;
            void AddButton(int index, InputGamePadButtons button)
            {
                if (IsPressed(index))
                {
                    buttons |= button;
                }
            }

            float ReadAxis(int index)
            {
                if ((uint)index >= (uint)this.axes.Length)
                {
                    return 0f;
                }

                Axis axis = this.axes[index];
                return NormalizeAxis(state->Axes[axis.Offset], axis.Minimum, axis.Maximum);
            }
        }

        internal static float NormalizeAxis(int value, int minimum, int maximum)
        {
            if (maximum <= minimum)
            {
                return 0f;
            }

            return (float)Math.Clamp(((double)value - minimum) * 2.0 / ((double)maximum - minimum) - 1.0, -1.0, 1.0);
        }

        internal static InputGamePadButtons MapHat(uint value)
        {
            // DirectInput 用低 16 位全 1 表示中立；正常方向以百分之一度表示。
            if ((value & 0xFFFF) == 0xFFFF || value >= 36000)
            {
                return InputGamePadButtons.None;
            }

            int sector = (int)((value + 2250) / 4500) % 8;
            return sector switch
            {
                0 => InputGamePadButtons.DPadUp,
                1 => InputGamePadButtons.DPadUp | InputGamePadButtons.DPadRight,
                2 => InputGamePadButtons.DPadRight,
                3 => InputGamePadButtons.DPadRight | InputGamePadButtons.DPadDown,
                4 => InputGamePadButtons.DPadDown,
                5 => InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft,
                6 => InputGamePadButtons.DPadLeft,
                _ => InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadUp
            };
        }
    }
}
