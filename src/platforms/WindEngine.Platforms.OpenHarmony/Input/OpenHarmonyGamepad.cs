using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindEngine.Platforms.OpenHarmony
{
    // GameController C API 自 API 21 提供；动态加载以兼容旧系统。
    internal sealed unsafe class OpenHarmonyGamepad : IDisposable
    {
        private readonly Lock Gate = new();
        private readonly nint Library = LoadLibrary();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GamepadCallback(nint value);
        private readonly List<GamepadCallback> callbacks = new();
        private readonly Dictionary<string, nint> exports = [];
        private readonly List<nint> unregisterCallbacks = [];
        private readonly Dictionary<string, PadState> devices = [];
        private string selectedId;
        private int generation;
        private int nextDeviceId;
        private bool initialized;
        private bool disposed;
        public GamepadCapabilities GetCapabilities(int id)
        {
            lock (Gate)
            {
                foreach (var pad in devices.Values)
                    if (pad.Id == id) return new(true, pad.Name, GamepadRumble.None);
                return default;
            }
        }
        public InputGamePadState GetState()
        {
            lock (Gate)
            {
                if (!initialized && !disposed)
                {
                    initialized = true;
                    Initialize();
                }

                if (disposed)
                {
                    return default;
                }

                if (selectedId == null || !devices.ContainsKey(selectedId))
                {
                    selectedId = null;
                    foreach (string id in devices.Keys)
                    {
                        selectedId = id;
                        generation++;
                        break;
                    }
                }

                if (selectedId == null)
                {
                    return default;
                }

                return ReadState(devices[selectedId]);
            }
        }

        public InputGamePadPair GetPair() => GetGamePads().Pair;
        public InputGamePadFrame GetGamePads()
        {
            lock (Gate)
            {
                InputGamePadFrame frame = default;
                frame[0] = GetState();
                int count = 1;
                foreach (var entry in devices)
                {
                    if (entry.Key == selectedId) continue;
                    frame[count++] = ReadState(entry.Value);
                    if (count == InputGamePadFrame.Capacity) break;
                }
                return frame;
            }
        }

        private static InputGamePadState ReadState(PadState pad)
        {
            InputGamePadButtons buttons = GamepadButtonMapping.FromPositions(pad.Buttons | pad.HatButtons, pad.NintendoLayout);
            InputGamePadState state = new(pad.Id, buttons, pad.Stick, Math.Max(pad.LeftTrigger, pad.LeftTriggerButton ? 1f : 0f), Math.Max(pad.RightTrigger, pad.RightTriggerButton ? 1f : 0f), pad.RightStick)
            {
                Type = pad.Type
            };
            if (pad.JoyConSide != 0)
            {
                bool left = pad.JoyConSide == 1;
                // MMI 的 Joy-Con 通用布局保留竖握轴，X/Y 按 evdev 默认名称上报；
                // 上面的 A/B 交换已恢复 Nintendo 字母，可以直接交给横握转换。
                return GamepadButtonMapping.FromNintendoJoyCon(state, left, (buttons & (left ? InputGamePadButtons.RightShoulder : InputGamePadButtons.LeftShoulder)) != 0, (left ? state.RightTrigger : state.LeftTrigger) > 0.5f);
            }

            return state;
        }

        public void Reset()
        {
            lock (Gate)
            {
                foreach (PadState pad in devices.Values)
                {
                    pad.Buttons = pad.HatButtons = InputGamePadButtons.None;
                    pad.Stick = default;
                    pad.RightStick = default;
                    pad.LeftTrigger = pad.RightTrigger = 0;
                    pad.LeftTriggerButton = pad.RightTriggerButton = false;
                }

                generation++;
            }
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                devices.Clear();
            }

            Unregister();
            if (Library != 0)
            {
                NativeLibrary.Free(Library);
            }
        }

        private static nint LoadLibrary()
        {
            return NativeLibrary.TryLoad("libohgame_controller.z.so", out nint library) ? library : 0;
        }

        private void Initialize()
        {
            if (Library == 0)
            {
                return;
            }

            try
            {
                // 先解析所有访问器，避免在原生回调中才发现不完整的系统接口。
                foreach (string name in new[]
                {
                    "OH_GameDevice_GetAllDeviceInfos",
                    "OH_GameDevice_DestroyAllDeviceInfos",
                    "OH_GameDevice_AllDeviceInfos_GetCount",
                    "OH_GameDevice_AllDeviceInfos_GetDeviceInfo",
                    "OH_GameDevice_DeviceEvent_GetChangedType",
                    "OH_GameDevice_DeviceEvent_GetDeviceInfo",
                    "OH_GameDevice_DestroyDeviceInfo",
                    "OH_GameDevice_DeviceInfo_GetDeviceId",
                    "OH_GameDevice_DeviceInfo_GetDeviceType",
                    "OH_GamePad_ButtonEvent_GetDeviceId",
                    "OH_GameDevice_DeviceInfo_GetName",
                    "OH_GamePad_ButtonEvent_GetButtonAction",
                    "OH_GamePad_AxisEvent_GetDeviceId",
                    "OH_GamePad_AxisEvent_GetAxisSourceType",
                    "OH_GamePad_AxisEvent_GetXAxisValue",
                    "OH_GamePad_AxisEvent_GetYAxisValue",
                    "OH_GamePad_AxisEvent_GetHatXAxisValue",
                    "OH_GamePad_AxisEvent_GetHatYAxisValue",
                    "OH_GamePad_AxisEvent_GetBrakeAxisValue",
                    "OH_GamePad_AxisEvent_GetGasAxisValue",
                    "OH_GamePad_AxisEvent_GetZAxisValue",
                    "OH_GamePad_AxisEvent_GetRZAxisValue"
                }

                )
                {
                    exports.Add(name, NativeLibrary.GetExport(Library, name));
                }

                Register("OH_GameDevice_", "DeviceMonitor", OnDevice);
                Register("OH_GamePad_ButtonA_", "ButtonInputMonitor", OnA);
                Register("OH_GamePad_ButtonB_", "ButtonInputMonitor", OnB);
                Register("OH_GamePad_ButtonX_", "ButtonInputMonitor", OnX);
                Register("OH_GamePad_ButtonY_", "ButtonInputMonitor", OnY);
                RegisterStickButton("OH_GamePad_LeftThumbstick_", OnLeftStick);
                RegisterStickButton("OH_GamePad_RightThumbstick_", OnRightStick);
                Register("OH_GamePad_LeftShoulder_", "ButtonInputMonitor", OnLeftShoulder);
                Register("OH_GamePad_RightShoulder_", "ButtonInputMonitor", OnRightShoulder);
                Register("OH_GamePad_LeftTrigger_", "ButtonInputMonitor", OnLeftTrigger);
                Register("OH_GamePad_RightTrigger_", "ButtonInputMonitor", OnRightTrigger);
                Register("OH_GamePad_Dpad_LeftButton_", "ButtonInputMonitor", OnLeft);
                Register("OH_GamePad_Dpad_RightButton_", "ButtonInputMonitor", OnRight);
                Register("OH_GamePad_Dpad_UpButton_", "ButtonInputMonitor", OnUp);
                Register("OH_GamePad_Dpad_DownButton_", "ButtonInputMonitor", OnDown);
                foreach (string source in new[]
                {
                    "Dpad",
                    "LeftThumbstick",
                    "RightThumbstick",
                    "LeftTrigger",
                    "RightTrigger"
                }

                )
                {
                    Register($"OH_GamePad_{source}_", "AxisInputMonitor", OnAxis);
                }

                ReadDevices();
            }
            catch (Exception ex)
            {
                Unregister();
                devices.Clear();
                Hilog.Warn("WindEngine", $"OpenHarmony GameController initialization failed: {ex.Message}");
            }
        }

        private void RegisterStickButton(string prefix, GamepadCallback callback)
        {
            if (NativeLibrary.TryGetExport(Library, prefix + "RegisterButtonInputMonitor", out _) &&
                NativeLibrary.TryGetExport(Library, prefix + "UnregisterButtonInputMonitor", out _))
                Register(prefix, "ButtonInputMonitor", callback);
        }

        private void Register(string prefix, string suffix, GamepadCallback callback)
        {
            nint unregister = NativeLibrary.GetExport(Library, prefix + "Unregister" + suffix);
            nint register = NativeLibrary.GetExport(Library, prefix + "Register" + suffix);
            int result = ((delegate* unmanaged[Cdecl]<nint, int>)register)(Marshal.GetFunctionPointerForDelegate(callback));
            if (result != 0)
            {
                throw new InvalidOperationException($"{prefix}Register{suffix}: {result}");
            }

            callbacks.Add(callback);
            unregisterCallbacks.Add(unregister);
        }

        private void Unregister()
        {
            foreach (nint callback in unregisterCallbacks)
            {
                _ = ((delegate* unmanaged[Cdecl]<int>)callback)();
            }

            unregisterCallbacks.Clear();
            callbacks.Clear();
            // Library 保留至进程退出，允许已在途的原生回调安全返回。
        }

        private void ReadDevices()
        {
            nint infos = 0;
            if (((delegate* unmanaged[Cdecl]<nint*, int>)exports["OH_GameDevice_GetAllDeviceInfos"])(&infos) != 0)
            {
                return;
            }

            try
            {
                int count = GetInt("OH_GameDevice_AllDeviceInfos_GetCount", infos);
                for (int i = 0; i < count; i++)
                {
                    nint info = 0;
                    if (((delegate* unmanaged[Cdecl]<nint, int, nint*, int>)exports["OH_GameDevice_AllDeviceInfos_GetDeviceInfo"])(infos, i, &info) == 0)
                    {
                        ReadDeviceInfo(info, true);
                    }
                }
            }
            finally
            {
                _ = ((delegate* unmanaged[Cdecl]<nint*, int>)exports["OH_GameDevice_DestroyAllDeviceInfos"])(&infos);
            }
        }

        private void ReadDeviceInfo(nint info, bool connected)
        {
            try
            {
                if (GetInt("OH_GameDevice_DeviceInfo_GetDeviceType", info) != 1)
                {
                    return;
                }

                string id = GetString("OH_GameDevice_DeviceInfo_GetDeviceId", info);
                if (id == null)
                {
                    return;
                }

                if (connected)
                {
                    string name = GetString("OH_GameDevice_DeviceInfo_GetName", info);
                    devices.TryAdd(id, new PadState { Id = ++nextDeviceId, Name = name, Type = GamepadButtonMapping.Classify(name), NintendoLayout = GamepadButtonMapping.IsNintendoLayout(name), JoyConSide = GamepadButtonMapping.GetJoyConSide(name) });
                }
                else
                {
                    devices.Remove(id);
                    if (selectedId == id)
                    {
                        selectedId = null;
                    }
                }
            }
            finally
            {
                _ = ((delegate* unmanaged[Cdecl]<nint*, int>)exports["OH_GameDevice_DestroyDeviceInfo"])(&info);
            }
        }

        private int GetInt(string name, nint value)
        {
            int result = -1;
            return ((delegate* unmanaged[Cdecl]<nint, int*, int>)exports[name])(value, &result) == 0 ? result : -1;
        }

        private float GetAxis(string axis, nint value, bool trigger = false)
        {
            double result = 0;
            _ = ((delegate* unmanaged[Cdecl]<nint, double*, int>)exports[$"OH_GamePad_AxisEvent_Get{axis}AxisValue"])(value, &result);
            return double.IsFinite(result) ? (float)Math.Clamp(result, trigger ? 0 : -1, 1) : 0;
        }

        private string GetString(string name, nint value)
        {
            byte* result = null;
            try
            {
                return ((delegate* unmanaged[Cdecl]<nint, byte**, int>)exports[name])(value, &result) == 0 ? Marshal.PtrToStringUTF8((nint)result) : null;
            }
            finally
            {
                // C API 的字符串访问器返回 malloc 分配的副本。
                NativeMemory.Free(result);
            }
        }

        private void Dispatch(nint value, InputGamePadButtons button, int kind)
        {
            try
            {
                lock (Gate)
                {
                    OpenHarmonyGamepad current = this;
                    if (current == null || current.disposed)
                    {
                        return;
                    }

                    if (kind == 2)
                    {
                        nint info = 0;
                        if (((delegate* unmanaged[Cdecl]<nint, nint*, int>)current.exports["OH_GameDevice_DeviceEvent_GetDeviceInfo"])(value, &info) == 0)
                        {
                            current.ReadDeviceInfo(info, current.GetInt("OH_GameDevice_DeviceEvent_GetChangedType", value) == 1);
                        }

                        return;
                    }

                    string id = current.GetString(kind == 1 ? "OH_GamePad_AxisEvent_GetDeviceId" : "OH_GamePad_ButtonEvent_GetDeviceId", value);
                    // 等待设备上线/枚举，忽略断连后仍在途的旧输入事件。
                    if (id == null || !current.devices.TryGetValue(id, out PadState pad))
                    {
                        return;
                    }

                    if (kind == 3 || kind == 4)
                    {
                        int action = current.GetInt("OH_GamePad_ButtonEvent_GetButtonAction", value);
                        if (action != 0 && action != 1)
                        {
                            return;
                        }

                        if (kind == 3)
                        {
                            pad.LeftTriggerButton = action == 0;
                        }
                        else
                        {
                            pad.RightTriggerButton = action == 0;
                        }
                    }
                    else if (kind == 0)
                    {
                        int action = current.GetInt("OH_GamePad_ButtonEvent_GetButtonAction", value);
                        if (action == 0)
                        {
                            pad.Buttons |= button;
                        }
                        else if (action == 1)
                        {
                            pad.Buttons &= ~button;
                        }
                    }
                    else
                    {
                        switch (current.GetInt("OH_GamePad_AxisEvent_GetAxisSourceType", value))
                        {
                            case 0:
                                float x = current.GetAxis("HatX", value);
                                float y = current.GetAxis("HatY", value);
                                pad.HatButtons = (x < -0.5f ? InputGamePadButtons.DPadLeft : x > 0.5f ? InputGamePadButtons.DPadRight : 0) | (y < -0.5f ? InputGamePadButtons.DPadUp : y > 0.5f ? InputGamePadButtons.DPadDown : 0);
                                break;
                            case 1:
                                pad.Stick = new InputPoint(current.GetAxis("X", value), -current.GetAxis("Y", value));
                                break;
                            case 2:
                                pad.RightStick = new InputPoint(current.GetAxis("Z", value), -current.GetAxis("RZ", value));
                                break;
                            case 3:
                                pad.LeftTrigger = current.GetAxis("Brake", value, true);
                                break;
                            case 4:
                                pad.RightTrigger = current.GetAxis("Gas", value, true);
                                break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Hilog.Warn("WindEngine", $"OpenHarmony GameController callback failed: {ex.Message}");
            }
        }

        private void OnA(nint value) => Dispatch(value, InputGamePadButtons.A, 0);
        private void OnB(nint value) => Dispatch(value, InputGamePadButtons.B, 0);
        private void OnX(nint value) => Dispatch(value, InputGamePadButtons.X, 0);
        private void OnY(nint value) => Dispatch(value, InputGamePadButtons.Y, 0);
        private void OnLeftStick(nint value) => Dispatch(value, InputGamePadButtons.LeftStick, 0);
        private void OnRightStick(nint value) => Dispatch(value, InputGamePadButtons.RightStick, 0);
        private void OnLeftShoulder(nint value) => Dispatch(value, InputGamePadButtons.LeftShoulder, 0);
        private void OnRightShoulder(nint value) => Dispatch(value, InputGamePadButtons.RightShoulder, 0);
        private void OnLeftTrigger(nint value) => Dispatch(value, 0, 3);
        private void OnRightTrigger(nint value) => Dispatch(value, 0, 4);
        private void OnLeft(nint value) => Dispatch(value, InputGamePadButtons.DPadLeft, 0);
        private void OnRight(nint value) => Dispatch(value, InputGamePadButtons.DPadRight, 0);
        private void OnUp(nint value) => Dispatch(value, InputGamePadButtons.DPadUp, 0);
        private void OnDown(nint value) => Dispatch(value, InputGamePadButtons.DPadDown, 0);
        private void OnAxis(nint value) => Dispatch(value, 0, 1);
        private void OnDevice(nint value) => Dispatch(value, 0, 2);
        private sealed class PadState
        {
            internal int Id;
            internal string Name;
            public InputGamePadType Type;
            public bool NintendoLayout;
            public int JoyConSide;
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
