using global::Android.Views;
using System;
using System.Collections.Generic;

namespace WindEngine.Platforms.Android
{
    internal sealed partial class AndroidGamepad
    {
        private readonly Lock sync = new();
        private readonly Dictionary<int, PadState> devices = new();
        private int? activeDeviceId;
        private long nextConnectionCheck;
        public InputGamePadState GetState()
        {
            lock (sync)
            {
                long now = Environment.TickCount64;
                if (now >= nextConnectionCheck)
                {
                    nextConnectionCheck = now + 1000;
                    // 系统缓存的设备包装对象可能与输入事件、后台震动共用，不能在轮询时 Dispose。
                    foreach (int id in devices.Keys)
                    {
                        if (!IsGamepad(InputDevice.GetDevice(id))) RemoveDevice(id);
                    }
                }

                if (!activeDeviceId.HasValue || !devices.ContainsKey(activeDeviceId.Value))
                {
                    activeDeviceId = null;
                    foreach (int id in devices.Keys)
                    {
                        activeDeviceId = id;
                        break;
                    }
                }

                if (!activeDeviceId.HasValue)
                {
                    return default;
                }

                return ReadState(activeDeviceId.Value, devices[activeDeviceId.Value]);
            }
        }

        public InputGamePadPair GetPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            lock (sync)
            {
                InputGamePadFrame frame = default;
                frame[0] = GetState();
                int count = 1;
                foreach (var entry in devices)
                {
                    if (entry.Key == activeDeviceId) continue;
                    frame[count++] = ReadState(entry.Key, entry.Value);
                    if (count == InputGamePadFrame.Capacity) break;
                }
                return frame;
            }
        }

        private static InputGamePadState ReadState(int id, PadState pad)
        {
            InputGamePadState state = new(id, pad.Buttons | pad.HatButtons, pad.Stick, Math.Max(pad.LeftTrigger, pad.LeftTriggerButton ? 1f : 0f), Math.Max(pad.RightTrigger, pad.RightTriggerButton ? 1f : 0f), pad.RightStick)
            {
                Type = pad.Type
            };
            if (pad.RawJoyConSide != 0)
            {
                bool left = pad.RawJoyConSide == 1;
                InputGamePadButtons labels = GamepadButtonMapping.FromNintendoLabels(GamepadButtonMapping.FromPositions(state.Buttons, true));
                // hid-nintendo 用另一侧的肩键/扳机上报单只的 SL/SR。
                return GamepadButtonMapping.FromNintendoJoyCon(state with { Buttons = labels }, left, (state.Buttons & (left ? InputGamePadButtons.RightShoulder : InputGamePadButtons.LeftShoulder)) != 0, (left ? state.RightTrigger : state.LeftTrigger) > 0.5f);
            }

            return state;
        }

        public bool HandleKey(KeyEvent e, bool pressed)
        {
            bool navigationButton = e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight or Keycode.DpadCenter or Keycode.Back;
            if (!KeyEvent.IsGamepadButton(e.KeyCode) && !navigationButton)
            {
                return false;
            }

            InputDevice device = e.Device;
            lock (sync)
            {
                if (!TryRegisterDevice(device, out PadState pad))
                {
                    return false;
                }

                InputGamePadButtons button = e.KeyCode switch
                {
                    Keycode.ButtonA or Keycode.DpadCenter => InputGamePadButtons.A,
                    Keycode.ButtonB => InputGamePadButtons.B,
                    Keycode.ButtonX => InputGamePadButtons.X,
                    Keycode.ButtonY => InputGamePadButtons.Y,
                    Keycode.ButtonStart => InputGamePadButtons.Start,
                    Keycode.ButtonSelect or Keycode.Back => InputGamePadButtons.Back,
                    Keycode.ButtonThumbl => InputGamePadButtons.LeftStick,
                    Keycode.ButtonThumbr => InputGamePadButtons.RightStick,
                    Keycode.ButtonL1 => InputGamePadButtons.LeftShoulder,
                    Keycode.ButtonR1 => InputGamePadButtons.RightShoulder,
                    Keycode.DpadUp => InputGamePadButtons.DPadUp,
                    Keycode.DpadDown => InputGamePadButtons.DPadDown,
                    Keycode.DpadLeft => InputGamePadButtons.DPadLeft,
                    Keycode.DpadRight => InputGamePadButtons.DPadRight,
                    _ => InputGamePadButtons.None
                };
                if (pad.RawJoyConSide != 0)
                {
                    // Generic.kl 的 X/Y 顺序不同于 Pro 专用 keylayout，按 evdev 扫描码恢复位置。
                    button = e.ScanCode switch
                    {
                        304 => InputGamePadButtons.A,
                        305 => InputGamePadButtons.B,
                        307 => InputGamePadButtons.Y,
                        308 => InputGamePadButtons.X,
                        _ => button
                    };
                }
                else if (e.KeyCode is Keycode.ButtonA or Keycode.ButtonB or Keycode.ButtonX or Keycode.ButtonY)
                {
                    button = GamepadButtonMapping.FromPositions(button, pad.NintendoLayout);
                }

                pad.Buttons = pressed ? pad.Buttons | button : pad.Buttons & ~button;
                if (e.KeyCode == Keycode.ButtonL2)
                {
                    pad.LeftTriggerButton = pressed;
                }
                else if (e.KeyCode == Keycode.ButtonR2)
                {
                    pad.RightTriggerButton = pressed;
                }
            }

            // 包括未映射的手柄按钮，避免兼容事件再进入键盘/系统返回路径。
            // 音量、媒体等非手柄按键继续交给原有入口。
            return true;
        }

        public bool HandleMotion(MotionEvent e)
        {
            if (!e.IsFromSource(InputSourceType.Joystick) && !e.IsFromSource(InputSourceType.Gamepad))
            {
                return false;
            }

            InputDevice device = e.Device;
            lock (sync)
            {
                if (!TryRegisterDevice(device, out PadState pad))
                {
                    return false;
                }

                pad.Stick = new InputPoint(e.GetAxisValue(Axis.X), -e.GetAxisValue(Axis.Y));
                pad.RightStick = new InputPoint(e.GetAxisValue(Axis.Z), -e.GetAxisValue(Axis.Rz));
                if (pad.RawRightAxes)
                {
                    pad.RightStick = new InputPoint(e.GetAxisValue(Axis.Rx), -e.GetAxisValue(Axis.Ry));
                }

                pad.LeftTrigger = Math.Max(e.GetAxisValue(Axis.Ltrigger), e.GetAxisValue(Axis.Brake));
                pad.RightTrigger = Math.Max(e.GetAxisValue(Axis.Rtrigger), e.GetAxisValue(Axis.Gas));
                float hatX = e.GetAxisValue(Axis.HatX);
                float hatY = e.GetAxisValue(Axis.HatY);
                pad.HatButtons = (hatX < -0.5f ? InputGamePadButtons.DPadLeft : InputGamePadButtons.None) | (hatX > 0.5f ? InputGamePadButtons.DPadRight : InputGamePadButtons.None) | (hatY < -0.5f ? InputGamePadButtons.DPadUp : InputGamePadButtons.None) | (hatY > 0.5f ? InputGamePadButtons.DPadDown : InputGamePadButtons.None);
            }

            return true;
        }

        public void Clear()
        {
            lock (sync)
            {
                foreach (int deviceId in devices.Keys)
                {
                    QueueVibration(deviceId, TimeSpan.Zero);
                }

                devices.Clear();
                activeDeviceId = null;
                nextConnectionCheck = 0;
            }
        }

        // 调用方持有 sync，保证注册与本次事件写入不会被 Clear/RemoveDevice 分开。
        private bool TryRegisterDevice(InputDevice device, out PadState pad)
        {
            pad = null;
            if (device == null)
            {
                return false;
            }

            int deviceId = device.Id;
            if (devices.TryGetValue(deviceId, out pad))
            {
                return true;
            }

            if (!IsGamepad(device))
            {
                return false;
            }

            pad = new PadState(device);
            devices.Add(deviceId, pad);
            activeDeviceId ??= deviceId;
            nextConnectionCheck = Environment.TickCount64 + 1000;
            return true;
        }

        private static bool IsGamepad(InputDevice device)
        {
            if (device == null || device.IsVirtual)
            {
                return false;
            }

            if ((device.Sources & InputSourceType.Gamepad) == InputSourceType.Gamepad)
            {
                return true;
            }

            if ((device.Sources & InputSourceType.Joystick) != InputSourceType.Joystick)
            {
                return false;
            }

            bool hasHorizontalAxis = false;
            bool hasVerticalAxis = false;
            foreach (InputDevice.MotionRange range in device.MotionRanges)
            {
                if ((range.Source & InputSourceType.Joystick) != InputSourceType.Joystick)
                {
                    continue;
                }

                hasHorizontalAxis |= range.Axis == Axis.X;
                hasVerticalAxis |= range.Axis == Axis.Y;
            }

            return hasHorizontalAxis && hasVerticalAxis;
        }

        private void RemoveDevice(int deviceId)
        {
            if (devices.Remove(deviceId))
            {
                QueueVibration(deviceId, TimeSpan.Zero);
            }

            if (activeDeviceId == deviceId)
            {
                activeDeviceId = null;
            }
        }

        private sealed class PadState
        {
            public PadState(InputDevice device)
            {
                Type = GamepadButtonMapping.Classify(device.Name, device.VendorId, device.ProductId);
                NintendoLayout = GamepadButtonMapping.IsNintendoLayout(device.Name, device.VendorId, device.ProductId);
                int side = GamepadButtonMapping.GetJoyConSide(device.Name, device.VendorId, device.ProductId);
                if (side == 1)
                {
                    bool[] keys = device.HasKeys([(int)Keycode.DpadUp, (int)Keycode.ButtonA]);
                    if (keys.Length == 2 && keys[0] && !keys[1])
                    {
                        RawJoyConSide = 1;
                    }
                }
                else if (side == 2 && device.GetMotionRange(Axis.X) == null)
                {
                    RawJoyConSide = 2;
                    RawRightAxes = device.GetMotionRange(Axis.Rx) != null && device.GetMotionRange(Axis.Ry) != null;
                }
            }

            public InputGamePadType Type { get; }
            public bool NintendoLayout { get; }
            public int RawJoyConSide { get; }
            public bool RawRightAxes { get; }

            public InputGamePadButtons Buttons;
            public InputGamePadButtons HatButtons;
            public InputPoint Stick;
            public InputPoint RightStick;
            public float LeftTrigger;
            public float RightTrigger;
            public bool LeftTriggerButton;
            public bool RightTriggerButton;
        }
    }
}
