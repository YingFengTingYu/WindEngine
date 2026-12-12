using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;

    internal interface IWindowsJoyCon : IWindowsHidGamepad
    {
        SwitchControllerKind Kind { get; }

        bool SlPressed { get; }

        bool SrPressed { get; }
    }

    // SDL 的单只横握方向，面键在旋转后按本游戏素材顺序映射。
    // 来源：SDL_hidapi_switch.c 的 HandleMiniControllerStateL/R，zlib 许可见 licenses/components/SDL-Input。
    internal static class JoyConPairGamepad
    {
        internal static InputGamePadState Combine(int id, InputGamePadState left, InputGamePadState right)
        {
            const InputGamePadButtons leftButtons = InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight | InputGamePadButtons.Back | InputGamePadButtons.LeftStick | InputGamePadButtons.LeftShoulder;
            const InputGamePadButtons rightButtons = InputGamePadButtons.A | InputGamePadButtons.B | InputGamePadButtons.X | InputGamePadButtons.Y | InputGamePadButtons.Start | InputGamePadButtons.RightShoulder;
            InputGamePadButtons buttons = (left.Buttons & leftButtons) | (right.Buttons & rightButtons);
            return new InputGamePadState(id, GamepadButtonMapping.FromPositions(buttons, true), left.LeftStick, left.LeftTrigger, right.RightTrigger, right.RightStick)
            {
                Type = InputGamePadType.Switch
            };
        }

        internal static InputGamePadState Horizontal(int id, InputGamePadState input, bool isLeft, bool sl, bool sr)
        {
            // HID 解码为 Xbox 位置，先恢复 Nintendo 字母，再复用 Switch 原生端的横握转换。
            InputGamePadButtons labels = GamepadButtonMapping.FromNintendoLabels(GamepadButtonMapping.FromPositions(input.Buttons, true));
            return GamepadButtonMapping.FromNintendoJoyCon(input with { DeviceId = id, Buttons = labels }, isLeft, sl, sr);
        }
    }
}
