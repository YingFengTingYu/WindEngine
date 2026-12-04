using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.iOS.Legacy
{
    internal static class LegacyGamepad
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeState
        {
            public int DeviceId;
            public InputGamePadButtons Buttons;
            public float LeftX, LeftY, LeftTrigger, RightTrigger, RightX, RightY;
            public int NintendoLayout;
            public InputGamePadType Type;
        }

        [DllImport("__Internal")]
        private static extern int WindLegacy_GetGamepadStateForPlayer(int player, out NativeState state);
        [DllImport("__Internal")]
        private static extern void WindLegacy_ResetGamepad();
        [DllImport("__Internal")]
        private static extern int WindLegacy_GetGamepadCapabilities(int deviceId, out InputGamePadButtons buttons, out GamepadAxes axes);
        internal static GamepadCapabilities GetCapabilities(int id) =>
            WindLegacy_GetGamepadCapabilities(id, out var buttons, out var axes) != 0 ? new(true, null, GamepadRumble.None, buttons, axes) : default;
        internal static InputGamePadPair GetPair() => new(ReadState(0), ReadState(1));
        internal static InputGamePadFrame GetGamePads()
        {
            InputGamePadFrame frame = default;
            for (int i = 0; i < InputGamePadFrame.Capacity; i++) frame[i] = ReadState(i);
            return frame;
        }
        internal static InputGamePadState GetState() => ReadState(0);
        private static InputGamePadState ReadState(int player)
        {
            if (WindLegacy_GetGamepadStateForPlayer(player, out NativeState state) == 0)
            {
                return default;
            }

            return new InputGamePadState(state.DeviceId, GamepadButtonMapping.FromPositions(state.Buttons, state.NintendoLayout != 0), new InputPoint(state.LeftX, state.LeftY), state.LeftTrigger, state.RightTrigger, new InputPoint(state.RightX, state.RightY))
            {
                Type = state.Type
            };
        }

        internal static void Reset()
        {
            WindLegacy_ResetGamepad();
        }
    }
}
