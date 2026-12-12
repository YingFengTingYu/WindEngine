using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Linq;

    // SDL_hidapijoystick.c：按物理路径保留接口，协议驱动优先于 DirectInput。
    // 本客户端启用 PS3/PS4/PS5、Switch/InputOnly/Switch2、Steam/Deck/Triton 驱动。
    internal sealed class SdlHidDriver : IDisposable
    {
        private readonly Dictionary<string, Device> devices = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Pair> pairs = [];
        private readonly SdlHidOutputQueue output = new();
        private readonly HashSet<string> ignored = new(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> lastPaths = new(StringComparer.OrdinalIgnoreCase);
        internal void Collect(List<SdlGamepadDevice> target)
        {
            foreach (var device in devices.Values)
            {
                if (!device.IsJoyCon && !device.Suppressed) target.Add(device);
            }
            target.AddRange(pairs);
        }

        internal bool Detect()
        {
            // 一次枚举结果在协议分派、USB/HID 组合与移除处理中共享，不在每个 presence 查询中再扫描。
            List<WindowsHidDescriptor> descriptors = WindowsHidEnumerator.Enumerate();
            List<string> usbPaths;
            try
            {
                usbPaths = WindowsUsbGamepadTransport.EnumerateSwitch2Paths();
            }
            catch (Exception)
            {
                usbPaths = [];
            }

            HashSet<string> present = new(descriptors.Select(d => d.Path).Concat(usbPaths), StringComparer.OrdinalIgnoreCase);
            bool changed = !this.lastPaths.SetEquals(present);
            this.lastPaths = present;
            this.ignored.Clear();
            foreach (string path in this.devices.Keys.ToArray())
            {
                Device device = this.devices[path];
                if (present.Contains(path) && !device.Removed)
                {
                    continue;
                }

                device.Remove();
                Close(device);
                this.devices.Remove(path);
                changed = true;
            }

            HashSet<Guid> usbContainers = [];
            foreach (Device device in this.devices.Values.Where(d => d.IsSwitch2))
            {
                Guid container = WindowsHidDeviceInfo.ReadContainer(device.Key);
                if (container != Guid.Empty)
                {
                    usbContainers.Add(container);
                }
            }

            foreach (string path in usbPaths)
            {
                if (this.devices.ContainsKey(path))
                {
                    continue;
                }

                try
                {
                    Guid container = WindowsHidDeviceInfo.ReadContainer(path);
                    if (container != Guid.Empty && usbContainers.Contains(container))
                    {
                        continue;
                    }

                    Device device = OpenSwitch2(path, container, descriptors);
                    if (device != null)
                    {
                        this.devices.Add(path, device);
                        changed = true;
                        if (container != Guid.Empty)
                        {
                            usbContainers.Add(container);
                        }
                    }
                }
                catch (Exception)
                {
                }
            }

            // USB 先于蓝牙打开，后续通过可靠序列号统一设备身份。
            foreach (WindowsHidDescriptor descriptor in descriptors.Where(d => IsCandidate(d.Vendor, d.Product) && (WindowsHidEnumerator.IsGamepadCollection(d) || SteamHidGamepad.Supports(d))).OrderBy(d => WindowsHidDeviceInfo.ReadBus(d.Path) == WindowsHidBus.Usb ? 0 : 1))
            {
                if (this.devices.ContainsKey(descriptor.Path))
                {
                    continue;
                }

                if (!WindowsHidEnumerator.IsGamepadCollection(descriptor) && !SteamHidGamepad.Supports(descriptor))
                {
                    continue;
                }

                try
                {
                    if (descriptor.Vendor == 0x057E && descriptor.Product is 0x2066 or 0x2067 or 0x2069 or 0x2073)
                    {
                        continue;
                    }

                    Device device = Open(descriptor);
                    if (device == null)
                    {
                        continue;
                    }

                    this.devices.Add(descriptor.Path, device);
                    changed = true;
                }
                catch (Exception)
                {
                }
            }

            ReconcileUsbPriority();
            ReconcilePairs();
            return changed;
        }

        internal bool Claims(string path, ushort vendor, ushort product) => this.ignored.Contains(path) || this.devices.Values.Any(d => !d.Removed && (string.Equals(d.Key, path, StringComparison.OrdinalIgnoreCase) || d.Vendor == vendor && d.Product == product));
        internal static bool IsCandidate(ushort vendor, ushort product)
        {
            SdlControllerType family = SdlControllerDatabase.Classify(vendor, product);
            return family is SdlControllerType.PS3Controller or SdlControllerType.PS4Controller or SdlControllerType.PS5Controller or SdlControllerType.SwitchProController or SdlControllerType.SwitchJoyConLeft or SdlControllerType.SwitchJoyConRight or SdlControllerType.SwitchJoyConPair or SdlControllerType.SwitchInputOnlyController or SdlControllerType.SteamController or SdlControllerType.SteamControllerV2 or SdlControllerType.SteamControllerNeptune or SdlControllerType.SteamControllerTriton || vendor == 0x057E && product is 0x2006 or 0x2007 or 0x200E or 0x2017 or 0x2019 or 0x201E or 0x2066 or 0x2067 or 0x2069 || vendor == 0x054C && product == 0x0268 || vendor == 0x2563 && product == 0x0523 || vendor == 0x046D && product == 0xCAD1 || SdlControllerRules.IsSonyCandidate(vendor, product, family) || SteamHoriHidGamepad.Supports(vendor, product);
        }

        private Device Open(WindowsHidDescriptor descriptor)
        {
            string path = descriptor.Path;
            ushort vendor = descriptor.Vendor, product = descriptor.Product;
            SdlControllerType family = SdlControllerDatabase.Classify(vendor, product);
            if (vendor == 0x0F0D && product == 0x00F6 && SdlControllerRules.IsUnsupportedSwitchUsb(vendor, product, WindowsHidTransport.GetProductName(path, "")))
            {
                this.ignored.Add(path);
                return null;
            }

            SwitchControllerKind? kind = SdlControllerRules.JoyConKind(vendor, product, path);
            if (vendor == 0x057E)
            {
                if (product == 0x2017)
                {
                    kind = SwitchControllerKind.Snes;
                }

                if (product == 0x2019)
                {
                    kind = SwitchControllerKind.N64;
                }

                if (product == 0x201E)
                {
                    kind = SwitchControllerKind.Genesis;
                }

                if (product == 0x2007)
                {
                    string name = WindowsHidTransport.GetProductName(path, "");
                    if (name.StartsWith("NES Controller", StringComparison.Ordinal))
                    {
                        kind = SwitchControllerKind.NesRight;
                    }

                    if (name.StartsWith("HVC Controller", StringComparison.Ordinal))
                    {
                        kind = SwitchControllerKind.HvcRight;
                    }
                }

                if (product is 0x2006 or 0x2007 or 0x200E)
                {
                    this.ignored.Add(path);
                }
            }

            bool switchController = kind.HasValue || SdlControllerRules.IsSwitchProCandidate(vendor, product, family);
            bool inputOnly = family == SdlControllerType.SwitchInputOnlyController;
            bool steam = SteamHidGamepad.Supports(descriptor);
            bool hori = SteamHoriHidGamepad.Supports(vendor, product);
            bool originalPs3 = vendor == 0x054C && product == 0x0268 || vendor == 0x2563 && product == 0x0523;
            bool thirdPartyPs3 = family == SdlControllerType.PS3Controller || vendor == 0x046D && product == 0xCAD1;
            bool sony = SdlControllerRules.IsSonyCandidate(vendor, product, family);
            if (!switchController && !inputOnly && !steam && !hori && !originalPs3 && !thirdPartyPs3 && !sony)
            {
                return null;
            }

            bool readOnly = hori || inputOnly || thirdPartyPs3 && !originalPs3;
            int minimum = steam ? 20 : originalPs3 ? 7 : inputOnly ? 8 : 10;
            WindowsHidBus bus = WindowsHidDeviceInfo.ReadBus(path);
            WindowsHidTransport transport = WindowsHidTransport.Open(path, readOnly, minimum);
            if (transport == null && sony)
            {
                transport = WindowsHidTransport.Open(path, true, minimum);
            }

            if (transport == null)
            {
                return null;
            }

            SdlHidTransport shared = new(transport, this.output);
            IWindowsHidGamepad controller = null;
            bool accepted = false;
            try
            {
                if (switchController)
                {
                    SwitchProHidGamepad pad = new(shared, kind ?? SwitchControllerKind.Pro, product == 0x200E)
                    {
                        SourcePath = path
                    };
                    controller = pad;
                    if (!pad.PrepareIdentity(vendor == 0x057E && product == 0x2009, readAddress: true, detectClassic: kind.HasValue && (byte)kind.Value >= 7) || !pad.Initialize())
                    {
                        return null;
                    }
                }
                else
                {
                    WindowsHidGamepad pad;
                    if (inputOnly)
                    {
                        pad = new SwitchInputOnlyGamepad(shared, SdlControllerRules.InputOnlyUsesLabels(vendor, product));
                    }
                    else if (hori)
                    {
                        pad = new SteamHoriHidGamepad(shared, bus == WindowsHidBus.Bluetooth);
                    }
                    else if (steam)
                    {
                        pad = new SteamHidGamepad(shared, family, bus == WindowsHidBus.Bluetooth, product is 0x1142 or 0x1304 or 0x1305);
                    }
                    else if (originalPs3)
                    {
                        bool shanwan = vendor == 0x2563 || WindowsHidTransport.GetProductName(path, "").StartsWith("ShanWan", StringComparison.OrdinalIgnoreCase);
                        pad = new PlayStation3HidGamepad(shared, false, bus == WindowsHidBus.Bluetooth, shanwan);
                    }
                    else if (thirdPartyPs3)
                    {
                        if (!(vendor == 0x046D && product == 0xCAD1) && !PlayStation3HidGamepad.DetectThirdParty(transport))
                        {
                            return null;
                        }

                        pad = new PlayStation3HidGamepad(shared, true, false, analogButtons: !(vendor == 0x2563 && product == 0x0575));
                    }
                    else
                    {
                        SdlSonyDeviceProfile profile = SdlSonyDeviceProfile.Detect(vendor, product, family, transport);
                        if (profile == null)
                        {
                            return null;
                        }

                        pad = profile.DualSense ? new DualSenseHidGamepad(shared, profile) : new DualShock4HidGamepad(shared, profile);
                        pad.SonyConnection = SdlSonyConnection.Read(vendor, profile, bus, transport.ReadSerialNumber(), transport);
                    }

                    controller = pad;
                    pad.SourcePath = path;
                    if (!pad.Prepare())
                    {
                        return null;
                    }

                    pad.Connection = new(pad.ConnectionFamily, vendor, SdlHidConnection.NormalizeSerial(pad.ProtocolSerial ?? transport.ReadSerialNumber()), bus, pad.IsReceiver);
                    if (!pad.Initialize())
                    {
                        return null;
                    }
                }

                Device result = new(descriptor, controller);
                accepted = true;
                return result;
            }
            finally
            {
                if (!accepted)
                {
                    if (controller != null)
                    {
                        controller.Dispose();
                    }
                    else
                    {
                        shared.Dispose();
                    }
                }
            }
        }

        private Device OpenSwitch2(string path, Guid container, List<WindowsHidDescriptor> descriptors)
        {
            WindowsUsbGamepadTransport transport = WindowsUsbGamepadTransport.Open(path);
            if (transport == null)
            {
                return null;
            }

            SdlHidTransport shared = new(transport, this.output);
            Switch2HidGamepad controller = null;
            bool accepted = false;
            try
            {
                ushort product = transport.Product;
                if (transport.NeedsHidInput)
                {
                    WindowsHidTransport input = null;
                    if (container != Guid.Empty)
                    {
                        foreach (WindowsHidDescriptor hid in descriptors)
                        {
                            if (hid.Vendor == 0x057E && hid.Product == product && WindowsHidDeviceInfo.ReadContainer(hid.Path) == container)
                            {
                                input = WindowsHidTransport.Open(hid.Path, false, 64) ?? WindowsHidTransport.Open(hid.Path, true, 64);
                                if (input != null)
                                {
                                    break;
                                }
                            }
                        }
                    }

                    if (input == null)
                    {
                        return null;
                    }

                    transport.AttachHidInput(input);
                }

                controller = new(shared, shared, product)
                {
                    SourcePath = path
                };
                if (!controller.Initialize())
                {
                    return null;
                }

                accepted = true;
                return new(new(path, 0x057E, product, 0, 1, 5), controller);
            }
            finally
            {
                if (!accepted)
                {
                    if (controller != null)
                    {
                        controller.Dispose();
                    }
                    else
                    {
                        shared.Dispose();
                    }
                }
            }
        }

        private void ReconcileUsbPriority()
        {
            foreach (Device bluetooth in this.devices.Values)
            {
                if (bluetooth.Removed)
                {
                    continue;
                }

                bool suppressed = false;
                foreach (Device usb in this.devices.Values)
                {
                    if (usb.Removed || ReferenceEquals(bluetooth, usb))
                    {
                        continue;
                    }

                    bool same = bluetooth.Controller is SwitchProHidGamepad a && usb.Controller is SwitchProHidGamepad b && a.CanReplaceWith(b);
                    if (bluetooth.Controller is WindowsHidGamepad left && usb.Controller is WindowsHidGamepad right)
                    {
                        same |= left.SonyConnection?.CanReplaceWith(right.SonyConnection) == true || left.Connection?.CanReplaceWith(right.Connection) == true;
                    }

                    if (same)
                    {
                        suppressed = true;
                        break;
                    }
                }

                bluetooth.SetSuppressed(suppressed);
            }
        }

        private void ReconcilePairs()
        {
            List<Device> joycons = this.devices.Values.Where(d => d.IsJoyCon && !d.Removed && !d.Suppressed).ToList();
            foreach (Pair pair in this.pairs.ToArray())
            {
                if (pair.Members.All(joycons.Contains))
                {
                    foreach (Device member in pair.Members)
                    {
                        joycons.Remove(member);
                    }
                }
                else
                {
                    pair.Remove();
                    pair.Dispose();
                    this.pairs.Remove(pair);
                }
            }

            // 单只实例等另一侧到达时再组合，拓扑改变产生新 instance ID。
            foreach (Pair pair in this.pairs.ToArray())
            {
                if (pair.Members.Count != 1)
                {
                    continue;
                }

                Device partner = joycons.FirstOrDefault(d => d.Kind != pair.Members[0].Kind && d.IsSwitch2 == pair.Members[0].IsSwitch2);
                if (partner == null)
                {
                    continue;
                }

                List<Device> members = [pair.Members[0], partner];
                pair.Remove();
                pair.Dispose();
                this.pairs.Remove(pair);
                this.pairs.Add(new Pair(members));
                joycons.Remove(partner);
            }

            while (joycons.Count > 0)
            {
                Device first = joycons[0];
                joycons.RemoveAt(0);
                Device partner = joycons.FirstOrDefault(d => d.Kind != first.Kind && d.IsSwitch2 == first.IsSwitch2);
                List<Device> members = [first];
                if (partner != null)
                {
                    members.Add(partner);
                    joycons.Remove(partner);
                }

                this.pairs.Add(new Pair(members));
            }

            foreach (Device device in this.devices.Values)
            {
                if (device.Controller is Switch2HidGamepad pad)
                {
                    pad.IsPaired = this.pairs.Any(p => p.Members.Count == 2 && p.Members.Contains(device));
                }
            }
        }

        internal bool Update()
        {
            bool removed = false;
            foreach (Device device in this.devices.Values)
            {
                bool wasRemoved = device.Removed;
                try
                {
                    device.Update();
                }
                catch (Exception)
                {
                    device.Remove();
                }

                removed |= !wasRemoved && device.Removed;
            }

            ReconcileUsbPriority();
            ReconcilePairs();
            foreach (Pair pair in this.pairs)
            {
                pair.Update();
            }

            return removed;
        }

        public void Dispose()
        {
            try
            {
                foreach (Pair pair in this.pairs)
                {
                    Close(pair);
                }

                foreach (Device device in this.devices.Values)
                {
                    Close(device);
                }

                this.pairs.Clear();
                this.devices.Clear();
            }
            finally
            {
                this.output.Dispose();
            }
        }

        private static void Close(SdlGamepadDevice device)
        {
            try
            {
                device.Dispose();
            }
            catch (Exception)
            {
            }
        }

        private sealed class Device(WindowsHidDescriptor descriptor, IWindowsHidGamepad controller) : SdlGamepadDevice
        {
            internal IWindowsHidGamepad Controller => controller;
            internal ushort Vendor => descriptor.Vendor;
            internal ushort Product => descriptor.Product;
            internal bool Suppressed { get; private set; }

            internal void SetSuppressed(bool value)
            {
                if (Suppressed == value)
                {
                    return;
                }

                Suppressed = value;
                ResetInstance();
            }

            internal bool IsSwitch2 => controller is Switch2HidGamepad;
            internal SwitchControllerKind? Kind => controller is IWindowsJoyCon joy ? joy.Kind : null;
            internal bool IsJoyCon => Kind is SwitchControllerKind.JoyConLeft or SwitchControllerKind.JoyConRight;
            internal override string Key => descriptor.Path;
            internal override string MappingKey => $"hid:{Vendor:X4}:{Product:X4}";
            internal override string Name => controller is WindowsHidGamepad pad ? pad.Name : "Switch " + Kind;
            internal override bool Disconnected => Removed || controller is WindowsHidGamepad { HasConnectedInput: false };
            public override bool SupportsRumble => !Suppressed && controller is IWindowsHidRumble { SupportsRumble: true };
            public override int RumbleRefreshMilliseconds => (controller as IWindowsHidRumble)?.RumbleRefreshMilliseconds ?? 0;

            private int layout;
            private bool disposed;
            public override bool ReadState(int deviceId, out InputGamePadState state)
            {
                bool alive = controller.ReadState(deviceId, out state);
                // Joy-Con 成员保留原始位置布局，配对/横握完成后只转换一次。
                if (!IsJoyCon && !(Vendor == 0x057E && Product == 0x2073) && (controller is SwitchInputOnlyGamepad || Kind is SwitchControllerKind.Pro or SwitchControllerKind.LicensedPro))
                {
                    state = state with
                    {
                        Buttons = GamepadButtonMapping.FromPositions(state.Buttons, true)
                    };
                }

                if (controller is IWindowsHidLayout revision && revision.LayoutRevision != this.layout)
                {
                    this.layout = revision.LayoutRevision;
                    ResetInstance();
                    state = default;
                }

                if (state.IsConnected)
                {
                    state = state with
                    {
                        Type = controller switch
                        {
                            PlayStation3HidGamepad or DualShock4HidGamepad or DualSenseHidGamepad => InputGamePadType.PlayStation,
                            SteamHidGamepad or SteamHoriHidGamepad => InputGamePadType.Steam,
                            SwitchInputOnlyGamepad => InputGamePadType.Switch,
                            IWindowsJoyCon when Kind == SwitchControllerKind.JoyConLeft => InputGamePadType.JoyConLeft,
                            IWindowsJoyCon when Kind == SwitchControllerKind.JoyConRight => InputGamePadType.JoyConRight,
                            IWindowsJoyCon when Kind is SwitchControllerKind.Pro or SwitchControllerKind.LicensedPro => InputGamePadType.Switch,
                            _ => InputGamePadType.Xbox
                        }
                    };
                }

                if (Suppressed)
                {
                    state = default;
                }

                return alive;
            }

            public override bool SetRumble(ushort lowFrequency, ushort highFrequency) => !this.disposed && controller is IWindowsHidRumble output && output.SetRumble(lowFrequency, highFrequency);
            public override void Dispose()
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                controller.Dispose();
            }
        }

        private sealed class Pair(List<Device> members) : SdlGamepadDevice
        {
            private readonly Dictionary<Device, int> memberInstances = members.ToDictionary(d => d, d => d.InstanceId);
            internal List<Device> Members => members;
            internal override string Key => "joycon:" + string.Join("+", members.Select(d => d.Key));
            internal override string MappingKey => "joycon";
            internal override string Name => members.Count == 2 ? "Joy-Con pair" : "Joy-Con " + members[0].Kind;
            public override bool SupportsRumble => members.Any(d => d.SupportsRumble);
            public override int RumbleRefreshMilliseconds => 50;

            public override bool ReadState(int deviceId, out InputGamePadState state)
            {
                state = default;
                if (members.Any(d => d.Removed || d.Suppressed))
                {
                    return false;
                }

                bool changed = false;
                foreach (Device member in members)
                {
                    if (this.memberInstances[member] != member.InstanceId)
                    {
                        changed = true;
                        this.memberInstances[member] = member.InstanceId;
                    }
                }

                if (changed)
                {
                    ResetInstance();
                    return true;
                }

                if (members.Any(d => !d.State.IsConnected))
                {
                    return true;
                }

                Device left = members.FirstOrDefault(d => d.Kind == SwitchControllerKind.JoyConLeft);
                Device right = members.FirstOrDefault(d => d.Kind == SwitchControllerKind.JoyConRight);
                if (left != null && right != null)
                {
                    state = JoyConPairGamepad.Combine(deviceId, left.State, right.State);
                }
                else
                {
                    Device single = members[0];
                    IWindowsJoyCon pad = (IWindowsJoyCon)single.Controller;
                    state = JoyConPairGamepad.Horizontal(deviceId, single.State, left != null, pad.SlPressed, pad.SrPressed);
                }

                return true;
            }

            public override bool SetRumble(ushort lowFrequency, ushort highFrequency)
            {
                bool success = true;
                foreach (Device device in members)
                {
                    ushort low = members.Count == 2 && device.Kind == SwitchControllerKind.JoyConRight ? (ushort)0 : lowFrequency;
                    ushort high = members.Count == 2 && device.Kind == SwitchControllerKind.JoyConLeft ? (ushort)0 : highFrequency;
                    try
                    {
                        if (device.SupportsRumble)
                        {
                            success &= device.SetRumble(low, high);
                        }
                    }
                    catch (Exception)
                    {
                        success = false;
                    }
                }

                return success;
            }

            public override void Dispose()
            {
                _ = SetRumble(0, 0);
            } // 物理接口由 driver 唯一拥有。
        }
    }
}
