using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input.Sdl
{
    using WindEngine;
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Threading;

    // C# 改写 SDL 3.4.16 SDL_dinputjoystick.c 的 Detect/Open/Update/Rumble 生命周期。
    internal sealed unsafe class SdlDirectInputDriver : IDisposable
    {
        private readonly nint window;
        private readonly bool xinputEnabled;
        private readonly Dictionary<Guid, Device> devices = [];
        private readonly HashSet<Guid> seen = [];
        private Func<string, ushort, ushort, bool> claimed;
        private nint input;
        private readonly bool comInitialized;
        internal void Collect(List<SdlGamepadDevice> target)
        {
            foreach (var device in devices.Values)
            {
                target.Add(device);
            }
        }

        internal SdlDirectInputDriver(nint window, bool xinputEnabled)
        {
            this.window = window;
            this.xinputEnabled = xinputEnabled;
            this.comInitialized = DirectInputNative.CoInitializeEx(0, 0) >= 0;
            if (!this.comInitialized)
            {
                return;
            }

            try
            {
                Guid iid = DirectInputNative.InterfaceId;
                nint created = 0;
                if (DirectInputNative.DirectInput8Create(Win32Native.GetModuleHandle(null), 0x0800, &iid, &created, 0) >= 0)
                {
                    this.input = created;
                }
                else
                {
                    DirectInputNative.Release(created);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // 旧系统缺少 DirectInput 时继续使用其余可用后端。
            }
        }

        internal void Detect(Func<string, ushort, ushort, bool> isClaimed)
        {
            if (this.input == 0)
            {
                return;
            }

            this.claimed = isClaimed;
            this.seen.Clear();
            GCHandle context = GCHandle.Alloc(this);
            int result;
            try
            {
                result = DirectInputNative.EnumDevices(this.input, &OnDevice, GCHandle.ToIntPtr(context));
            }
            finally
            {
                context.Free();
                this.claimed = null;
            }

            // 枚举失败不等于所有设备都被拔出。
            if (result < 0)
            {
                return;
            }

            foreach (Guid id in new List<Guid>(this.devices.Keys))
            {
                if (this.seen.Contains(id))
                {
                    continue;
                }

                this.devices[id].Remove();
                this.devices[id].Dispose();
                this.devices.Remove(id);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnDevice(DirectInputNative.DeviceInstance* instance, nint context)
        {
            try
            {
                ((SdlDirectInputDriver)GCHandle.FromIntPtr(context).Target).Visit(instance);
            }
            catch (Exception)
            {
            }

            return 1;
        }

        private void Visit(DirectInputNative.DeviceInstance* instance)
        {
            if ((instance->Type & 0x10000) == 0)
            {
                return;
            } // SDL DirectInput 8 后端只接受 HID 设备。

            Guid id = instance->InstanceId;
            if (this.devices.TryGetValue(id, out Device existing))
            {
                if (!existing.Removed && !this.claimed(existing.Path, existing.Vendor, existing.Product))
                {
                    this.seen.Add(id);
                }

                return;
            }

            nint handle = 0;
            try
            {
                if (DirectInputNative.CreateDevice(this.input, &id, &handle) < 0 || handle == 0)
                {
                    return;
                }

                DirectInputNative.PropertyPath path = default;
                path.Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyPath));
                if (DirectInputNative.GetProperty(handle, DirectInputNative.PathProperty, &path) < 0)
                {
                    return;
                }

                string devicePath = new(path.Path);
                DirectInputNative.PropertyDword identity = new()
                {
                    Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyDword))
                };
                if (DirectInputNative.GetProperty(handle, DirectInputNative.VidPidProperty, &identity) < 0)
                {
                    identity.Value = *(uint*)&instance->ProductId;
                }

                ushort vendor = (ushort)identity.Value;
                ushort product = (ushort)(identity.Value >> 16);
                SdlControllerType type = SdlControllerDatabase.Classify(vendor, product);
                if (this.xinputEnabled && (devicePath.Contains("IG_", StringComparison.OrdinalIgnoreCase) || type is SdlControllerType.XBox360Controller or SdlControllerType.XBoxOneController || vendor == 0x28DE && product == 0x11FF))
                {
                    return;
                }

                if (this.claimed(devicePath, vendor, product))
                {
                    return;
                }

                string name = new(instance->ProductName);
                Device device = new(handle, this.window, id, devicePath, vendor, product, name);
                handle = 0;
                try
                {
                    if (!device.Open())
                    {
                        device.Dispose();
                        return;
                    }
                }
                catch
                {
                    device.Dispose();
                    throw;
                }

                this.devices.Add(id, device);
                this.seen.Add(id);
            }
            finally
            {
                DirectInputNative.Release(handle);
            }
        }

        public void Dispose()
        {
            foreach (Device device in this.devices.Values)
            {
                device.Dispose();
            }

            this.devices.Clear();
            DirectInputNative.Release(this.input);
            this.input = 0;
            if (this.comInitialized)
            {
                DirectInputNative.CoUninitialize();
            }
        }

        private sealed class Device(nint handle, nint window, Guid instance, string path, ushort vendor, ushort product, string name) : SdlGamepadDevice
        {
            private nint device = handle;
            private nint effect;
            private bool buffered;
            private bool firstUpdate = true;
            private bool forceFeedback;
            private DirectInputMapping mapping;
            private DirectInputNative.JoystickState last;
            private readonly List<DirectInputMapping.Axis> axes = [];
            private readonly List<int> buttons = [];
            private int hats;
            private int sliders;
            private int hatCount;
            internal string Path => path;
            internal ushort Vendor => vendor;
            internal ushort Product => product;
            internal override string Key => "dinput:" + instance;
            internal override string Name => name;
            internal override string MappingKey => $"dinput:{vendor:X4}:{product:X4}";
            internal override int Priority => 2;
            public override bool SupportsRumble => this.forceFeedback;
            public override int RumbleRefreshMilliseconds => 4000; // 游戏可连续延长效果；在本地 5 秒效果到期前续发。

            internal bool Open()
            {
                if (DirectInputNative.SetCooperativeLevel(this.device, window) < 0 || DirectInputNative.SetJoystickFormat(this.device) < 0)
                {
                    return false;
                }

                DirectInputNative.Capabilities caps = new()
                {
                    Size = (uint)sizeof(DirectInputNative.Capabilities)
                };
                // SDL 绕开已知会在 GetCapabilities 中崩溃的旧 EZFRD64 力反馈驱动。
                if (Win32Native.GetModuleHandle("EZFRD64.dll") == 0 && DirectInputNative.GetCapabilities(this.device, &caps) < 0)
                {
                    return false;
                }

                this.forceFeedback = (caps.Flags & 0x100) != 0;
                if (this.forceFeedback)
                {
                    if (DirectInputNative.Acquire(this.device) < 0)
                    {
                        return false;
                    }

                    _ = DirectInputNative.ForceCommand(this.device, 1); // DISFFC_RESET
                    if (DirectInputNative.Unacquire(this.device) < 0)
                    {
                        return false;
                    }

                    DirectInputNative.PropertyDword center = new()
                    {
                        Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyDword)),
                        Value = 1
                    };
                    _ = DirectInputNative.SetProperty(this.device, 9, &center); // DIPROP_AUTOCENTER
                }

                GCHandle context = GCHandle.Alloc(this);
                try
                {
                    if (DirectInputNative.EnumObjects(this.device, &OnObject, GCHandle.ToIntPtr(context)) < 0)
                    {
                        return false;
                    }
                }
                finally
                {
                    context.Free();
                }

                this.axes.Sort((a, b) => a.Offset.CompareTo(b.Offset));
                this.buttons.Sort();
                if (this.axes.Count == 0 && this.buttons.Count == 0 && this.hats == 0)
                {
                    return false;
                }

                ushort crc = path.Length == 0 ? SdlGamepadMapping.NameCrc(name) : WindowsHidTransport.GetNameCrc(path, name);
                this.mapping = new(vendor, product, this.axes.ToArray(), this.buttons.ToArray(), this.hats, name, crc);
                DirectInputNative.PropertyDword buffer = new()
                {
                    Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyDword)),
                    Value = 128
                };
                int result = DirectInputNative.SetProperty(this.device, DirectInputNative.BufferSizeProperty, &buffer);
                if (result < 0)
                {
                    return false;
                }

                this.buffered = result != 2; // DI_POLLEDDEVICE
                fixed (DirectInputNative.JoystickState* state = &this.last)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        state->Hats[i] = uint.MaxValue;
                    }
                }

                _ = DirectInputNative.Acquire(this.device);
                _ = DirectInputNative.Poll(this.device);
                Thread.Sleep(50); // SDL 等待驱动填充初始状态；只在后台打开设备时执行。
                return true;
            }

            [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
            private static int OnObject(DirectInputNative.ObjectInstance* item, nint context)
            {
                try
                {
                    ((Device)GCHandle.FromIntPtr(context).Target).AddObject(item);
                }
                catch (Exception)
                {
                }

                return 1;
            }

            private void AddObject(DirectInputNative.ObjectInstance* item)
            {
                // EnumObjects 给出驱动原生对象；按 SDL 的 DIJOYSTATE2 GUID/顺序分配，不能使用原生 dwOfs。
                if ((item->Type & 0x0C) != 0)
                {
                    if (this.buttons.Count < 128)
                    {
                        this.buttons.Add(this.buttons.Count);
                    }
                }
                else if ((item->Type & 0x10) != 0)
                {
                    if (this.hatCount < 4)
                    {
                        this.hats |= 1 << this.hatCount++;
                    }
                }
                else if ((item->Type & 3) != 0)
                {
                    int index = Array.IndexOf(DirectInputNative.AxisGuids, item->TypeId);
                    if (index == 6)
                    {
                        index += this.sliders++;
                    }

                    if (index < 0 || index >= 8 || this.axes.Exists(a => a.Offset == index))
                    {
                        return;
                    }

                    DirectInputNative.PropertyRange range = new()
                    {
                        Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyRange), item->Type, DirectInputNative.ById),
                        Minimum = -32768,
                        Maximum = 32767
                    };
                    if (DirectInputNative.SetProperty(this.device, DirectInputNative.RangeProperty, &range) < 0)
                    {
                        return;
                    }

                    DirectInputNative.PropertyDword deadzone = new()
                    {
                        Header = DirectInputNative.PropertyHeader.Create((uint)sizeof(DirectInputNative.PropertyDword), item->Type, DirectInputNative.ById)
                    };
                    if (DirectInputNative.SetProperty(this.device, DirectInputNative.DeadzoneProperty, &deadzone) < 0)
                    {
                        return;
                    }

                    this.axes.Add(new(index, -32768, 32767));
                }
            }

            public override bool ReadState(int deviceId, out InputGamePadState state)
            {
                // SDL 读取/Acquire 暂时失败时不发送释放事件，保留上次有效状态。
                state = State;
                int result = DirectInputNative.Poll(this.device);
                if (Lost(result))
                {
                    _ = DirectInputNative.Acquire(this.device);
                    _ = DirectInputNative.Poll(this.device);
                }

                fixed (DirectInputNative.JoystickState* data = &this.last)
                {
                    if (this.firstUpdate || !this.buffered)
                    {
                        result = ReadPolled(data);
                        if (result >= 0)
                        {
                            this.firstUpdate = false;
                        }
                    }
                    else
                    {
                        DirectInputNative.ObjectData* events = stackalloc DirectInputNative.ObjectData[128];
                        uint count = 128;
                        result = DirectInputNative.ReadEvents(this.device, events, &count);
                        if (Lost(result))
                        {
                            _ = DirectInputNative.Acquire(this.device);
                            count = 128;
                            result = DirectInputNative.ReadEvents(this.device, events, &count);
                        }

                        if (result >= 0)
                        {
                            for (int i = 0; i < Math.Min(count, 128); i++)
                            {
                                uint offset = events[i].Offset;
                                if (offset < 48 && offset % 4 == 0)
                                {
                                    *(uint*)((byte*)data + offset) = events[i].Data;
                                }
                                else if (offset is >= 48 and < 176)
                                {
                                    *((byte*)data + offset) = (byte)events[i].Data;
                                }
                            }

                            if (result == 1)
                            {
                                result = ReadPolled(data);
                            } // DI_BUFFEROVERFLOW：同步完整状态。
                        }
                    }

                    if (result >= 0)
                    {
                        state = this.mapping.Convert(deviceId, data);
                    }
                }

                // 与 SDL 一样，Acquire 暂时失败不销毁设备；移除由 Detect 的实例列表决定。
                return true;
            }

            private int ReadPolled(DirectInputNative.JoystickState* data)
            {
                int result = DirectInputNative.ReadState(this.device, data);
                if (Lost(result))
                {
                    _ = DirectInputNative.Acquire(this.device);
                    result = DirectInputNative.ReadState(this.device, data);
                }

                return result;
            }

            private static bool Lost(int result) => result == DirectInputNative.InputLost || result == DirectInputNative.NotAcquired;
            public override bool SetRumble(ushort lowFrequency, ushort highFrequency)
            {
                if (this.device == 0 || !this.forceFeedback)
                {
                    return false;
                }

                if (lowFrequency == 0 && highFrequency == 0)
                {
                    if (this.effect != 0)
                    {
                        DirectInputNative.StopEffect(this.effect);
                    }

                    return true;
                }

                // 保留 SDL CreateRumbleEffectData 的零初始化轴描述，不自行改成 X/Y 轴组合。
                uint* effectAxes = stackalloc uint[]
                {
                    0,
                    0
                };
                int* directions = stackalloc int[]
                {
                    0,
                    0
                };
                DirectInputNative.Periodic periodic = new()
                {
                    Magnitude = (uint)(((lowFrequency / 2 + highFrequency / 2) / 2) * 10000 / 32767),
                    Period = 1000000
                };
                DirectInputNative.Effect value = new()
                {
                    Size = (uint)sizeof(DirectInputNative.Effect),
                    Flags = 2 | 0x10,
                    Duration = 5000000,
                    Gain = 10000,
                    Trigger = uint.MaxValue,
                    AxisCount = 2,
                    Axes = effectAxes,
                    Directions = directions,
                    ParameterSize = (uint)sizeof(DirectInputNative.Periodic),
                    Parameters = &periodic
                };
                _ = DirectInputNative.Acquire(this.device);
                if (this.effect == 0)
                {
                    int reset = DirectInputNative.ForceCommand(this.device, 1);
                    if (Lost(reset) || reset == DirectInputNative.NotExclusiveAcquired)
                    {
                        if (DirectInputNative.Acquire(this.device) < 0)
                        {
                            return false;
                        }

                        reset = DirectInputNative.ForceCommand(this.device, 1);
                    }

                    if (reset < 0 || DirectInputNative.ForceCommand(this.device, 4) < 0)
                    {
                        return false;
                    } // DISFFC_SETACTUATORSON

                    Guid sine = new("13541C23-8E33-11D0-9AD0-00A0C9A06E35");
                    nint created = 0;
                    if (DirectInputNative.CreateEffect(this.device, &sine, &value, &created) < 0)
                    {
                        DirectInputNative.Release(created);
                        return false;
                    }

                    this.effect = created;
                }
                else
                {
                    int updated = DirectInputNative.UpdateEffect(this.effect, &value, 1 | 0x100);
                    if (Lost(updated) && DirectInputNative.Acquire(this.device) >= 0)
                    {
                        updated = DirectInputNative.UpdateEffect(this.effect, &value, 1 | 0x100);
                    }

                    if (updated < 0)
                    {
                        return false;
                    }
                }

                int started = DirectInputNative.StartEffect(this.effect);
                if ((Lost(started) || started == DirectInputNative.NotExclusiveAcquired) && DirectInputNative.Acquire(this.device) >= 0)
                {
                    started = DirectInputNative.StartEffect(this.effect);
                }

                return started >= 0;
            }

            public override void Dispose()
            {
                if (this.effect != 0)
                {
                    DirectInputNative.StopEffect(this.effect);
                    DirectInputNative.Release(this.effect);
                    this.effect = 0;
                }

                if (this.device != 0)
                {
                    DirectInputNative.Unacquire(this.device);
                    DirectInputNative.Release(this.device);
                    this.device = 0;
                }
            }
        }
    }
}
