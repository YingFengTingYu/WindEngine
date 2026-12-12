using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;

    // SDL_xinputjoystick.c：capabilities 发现槽位，按 slot/subtype 保留实例，GetState 更新已连接设备。
    // 本移植没有启用 Raw Input/WGI/GameInput，因此 XInput 设备由此后端独占。
    internal sealed unsafe class SdlXInputDriver : IDisposable
    {
        private nint library;
        private nint getState;
        private nint getCapabilities;
        private nint getCapabilitiesEx;
        private nint setState;
        private readonly Dictionary<uint, Device> devices = [];
        internal bool Enabled => this.library != 0;
        internal void Collect(List<SdlGamepadDevice> target)
        {
            foreach (var device in devices.Values)
            {
                target.Add(device);
            }
        }

        internal SdlXInputDriver()
        {
            foreach (string name in new[]
            {
                "xinput1_4.dll",
                "xinput1_3.dll",
                "xinput9_1_0.dll"
            }

            )
            {
                if (!NativeLibrary.TryLoad(name, typeof(SdlXInputDriver).Assembly, DllImportSearchPath.System32, out nint module))
                {
                    continue;
                }

                if (NativeLibrary.TryGetExport(module, "XInputGetState", out this.getState) && NativeLibrary.TryGetExport(module, "XInputGetCapabilities", out this.getCapabilities) && NativeLibrary.TryGetExport(module, "XInputSetState", out this.setState))
                {
                    this.library = module;
                    nint getStateEx = GetProcAddress(module, 100);
                    if (getStateEx != 0)
                    {
                        this.getState = getStateEx;
                    }

                    this.getCapabilitiesEx = GetProcAddress(module, 108); // SDL: XInput 1.4 的可选扩展能力导出。
                    break;
                }

                NativeLibrary.Free(module);
            }

            if (this.library == 0)
            {
                this.getState = this.getCapabilities = this.setState = 0;
            }
        }

        internal bool Detect(Func<string, ushort, ushort, bool> claimed)
        {
            if (this.library == 0)
            {
                return false;
            }

            bool changed = false;
            for (uint slot = 0; slot < 4; slot++)
            {
                Capabilities capabilities = default;
                bool present = ((delegate* unmanaged[Stdcall]<uint, uint, Capabilities*, uint>)this.getCapabilities)(slot, 1, &capabilities) == 0 && capabilities.Subtype != 0;
                if (present && this.getCapabilitiesEx != 0)
                {
                    CapabilitiesEx extended = default;
                    if (((delegate* unmanaged[Stdcall]<uint, uint, uint, CapabilitiesEx*, uint>)this.getCapabilitiesEx)(1, slot, 0, &extended) == 0)
                    {
                        ushort vendor = extended.Vendor, product = extended.Product;
                        if (product == 0 && (extended.Capabilities.Flags & 2) != 0)
                        {
                            vendor = 0x045E;
                            product = 0x028E;
                        }

                        if (claimed(string.Empty, vendor, product))
                        {
                            present = false;
                        }
                    }
                }

                if (this.devices.TryGetValue(slot, out Device current))
                {
                    if (present && !current.Removed && current.Subtype == capabilities.Subtype)
                    {
                        continue;
                    }

                    current.Remove();
                    current.Dispose();
                    this.devices.Remove(slot);
                    changed = true;
                }

                if (present)
                {
                    this.devices.Add(slot, new Device(this, slot, capabilities));
                    changed = true;
                }
            }

            return changed;
        }

        public void Dispose()
        {
            foreach (Device device in this.devices.Values)
            {
                device.Dispose();
            }

            this.devices.Clear();
            if (this.library != 0)
            {
                NativeLibrary.Free(this.library);
                this.library = 0;
            }
        }

        private sealed class Device : SdlGamepadDevice
        {
            private readonly SdlXInputDriver driver;
            private readonly uint slot;
            private bool rumble;
            private readonly bool canRumble;
            internal byte Subtype { get; }
            internal override string Key => $"xinput:{this.slot}";
            internal override string MappingKey => "xinput";
            internal override string Name => $"XInput Controller #{this.slot + 1}";
            internal override int Priority => 0;
            public override bool SupportsRumble => this.canRumble;

            internal override InputGamePadButtons? SupportedButtons { get; }
            internal override GamepadAxes? SupportedAxes { get; }

            internal Device(SdlXInputDriver driver, uint slot, Capabilities caps)
            {
                this.driver = driver;
                this.slot = slot;
                Subtype = caps.Subtype;
                SupportedButtons = (InputGamePadButtons)(caps.Gamepad.Buttons & 0xf3ff);
                var input = caps.Gamepad;
                SupportedAxes = ((input.LX | input.LY) != 0 ? GamepadAxes.LeftStick : 0) |
                    ((input.RX | input.RY) != 0 ? GamepadAxes.RightStick : 0) |
                    (input.LT != 0 ? GamepadAxes.LeftTrigger : 0) | (input.RT != 0 ? GamepadAxes.RightTrigger : 0);
                Vibration stop = default;
                this.canRumble = ((delegate* unmanaged[Stdcall]<uint, Vibration*, uint>)driver.setState)(slot, &stop) == 0;
            }

            public override bool ReadState(int deviceId, out InputGamePadState state)
            {
                XState input = default;
                uint result = ((delegate* unmanaged[Stdcall]<uint, XState*, uint>)this.driver.getState)(this.slot, &input);
                state = State;
                // SDL 由 Detect 确认移除；单次 GetState 失败不销毁槽位，后续帧仍能恢复。
                if (result != 0)
                {
                    return true;
                }

                // SDL 对 XInputOnGameInput 不依赖 packet number；零号或重复号也能更新状态。
                const InputGamePadButtons buttons = InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight | InputGamePadButtons.Back | InputGamePadButtons.Start | InputGamePadButtons.A | InputGamePadButtons.B | InputGamePadButtons.X | InputGamePadButtons.Y | InputGamePadButtons.LeftStick | InputGamePadButtons.RightStick | InputGamePadButtons.LeftShoulder | InputGamePadButtons.RightShoulder;
                Gamepad pad = input.Gamepad;
                state = new(deviceId, (InputGamePadButtons)pad.Buttons & buttons, new(Axis(pad.LX), Axis(pad.LY)), pad.LT / 255f, pad.RT / 255f, new(Axis(pad.RX), Axis(pad.RY)));
                return true;
            }

            public override bool SetRumble(ushort lowFrequency, ushort highFrequency)
            {
                if (!this.canRumble)
                {
                    return false;
                }

                this.rumble = lowFrequency != 0 || highFrequency != 0;
                Vibration value = new()
                {
                    Low = lowFrequency,
                    High = highFrequency
                };
                return ((delegate* unmanaged[Stdcall]<uint, Vibration*, uint>)this.driver.setState)(this.slot, &value) == 0;
            }

            public override void Dispose()
            {
                if (this.rumble)
                {
                    _ = SetRumble(0, 0);
                }
            }
        }

        internal static float Axis(short value) => value < 0 ? value / 32768f : value / 32767f;
        [StructLayout(LayoutKind.Sequential)]
        private struct Gamepad
        {
            internal ushort Buttons;
            internal byte LT, RT;
            internal short LX, LY, RX, RY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XState
        {
            internal uint Packet;
            internal Gamepad Gamepad;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Vibration
        {
            internal ushort Low, High;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Capabilities
        {
            internal byte Type, Subtype;
            internal ushort Flags;
            internal Gamepad Gamepad;
            internal Vibration Vibration;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CapabilitiesEx
        {
            internal Capabilities Capabilities;
            internal ushort Vendor, Product, Version, Unknown;
            internal uint SteamSlot;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern nint GetProcAddress(nint module, nint ordinal);
    }
}
