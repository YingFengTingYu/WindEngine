using WindEngine.Platforms.Windows.Input.Sdl;
namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using System.Runtime.InteropServices;

    // 只绑定本客户端需要的 DirectInput 8 Unicode 接口；不依赖运行时 COM 封送，兼容 NativeAOT。
    internal static unsafe class DirectInputNative
    {
        internal const int InputLost = unchecked((int)0x8007001E);
        internal const int NotAcquired = unchecked((int)0x8007000C);
        internal const int OtherAppHasPriority = unchecked((int)0x80070005);
        internal const int NotExclusiveAcquired = unchecked((int)0x80040205);
        internal const uint ByOffset = 1;
        internal const uint ById = 2;
        internal const uint BufferSizeProperty = 1;
        internal const uint RangeProperty = 4;
        internal const uint DeadzoneProperty = 5;
        internal const uint PathProperty = 12;
        internal const uint VidPidProperty = 24;
        internal static readonly Guid InterfaceId = new("BF798031-483A-4DA2-AA99-5D64ED369700");
        internal static readonly Guid[] AxisGuids = [new("A36D02E0-C9F3-11CF-BFC7-444553540000"), // X
 new("A36D02E1-C9F3-11CF-BFC7-444553540000"), // Y
 new("A36D02E2-C9F3-11CF-BFC7-444553540000"), // Z
 new("A36D02F4-C9F3-11CF-BFC7-444553540000"), // Rx
 new("A36D02F5-C9F3-11CF-BFC7-444553540000"), // Ry
 new("A36D02E3-C9F3-11CF-BFC7-444553540000"), // Rz
 new("A36D02E4-C9F3-11CF-BFC7-444553540000"), // Slider 0
 new("A36D02E4-C9F3-11CF-BFC7-444553540000") // Slider 1
        ];
        [DllImport("dinput8.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int DirectInput8Create(nint instance, uint version, Guid* iid, nint* input, nint outer);
        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern int CoInitializeEx(nint reserved, uint mode);
        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern void CoUninitialize();
        private static void** Table(nint instance) => *(void***)instance;
        internal static void Release(nint instance)
        {
            if (instance != 0)
            {
                _ = ((delegate* unmanaged[Stdcall]<nint, uint>)Table(instance)[2])(instance);
            }
        }

        internal static int CreateDevice(nint input, Guid* id, nint* device) => ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, nint, int>)Table(input)[3])(input, id, device, 0);
        internal static int EnumDevices(nint input, delegate* unmanaged[Stdcall]<DeviceInstance*, nint, int> callback, nint context) => ((delegate* unmanaged[Stdcall]<nint, uint, delegate* unmanaged[Stdcall]<DeviceInstance*, nint, int>, nint, uint, int>)Table(input)[4])(input, 4, callback, context, 1); // DI8DEVCLASS_GAMECTRL, DIEDFL_ATTACHEDONLY
        internal static int GetDeviceStatus(nint input, Guid* id) => ((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Table(input)[5])(input, id);
        internal static int GetProperty(nint device, uint property, void* value) => ((delegate* unmanaged[Stdcall]<nint, nint, void*, int>)Table(device)[5])(device, (nint)property, value);
        internal static int SetProperty(nint device, uint property, void* value) => ((delegate* unmanaged[Stdcall]<nint, nint, void*, int>)Table(device)[6])(device, (nint)property, value);
        internal static int Acquire(nint device) => ((delegate* unmanaged[Stdcall]<nint, int>)Table(device)[7])(device);
        internal static int Unacquire(nint device) => ((delegate* unmanaged[Stdcall]<nint, int>)Table(device)[8])(device);
        internal static int ReadState(nint device, JoystickState* state) => ((delegate* unmanaged[Stdcall]<nint, uint, void*, int>)Table(device)[9])(device, (uint)sizeof(JoystickState), state);
        internal static int SetCooperativeLevel(nint device, nint window) => ((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Table(device)[13])(device, window, 1 | 8); // SDL: EXCLUSIVE | BACKGROUND
        internal static int GetCapabilities(nint device, Capabilities* caps) => ((delegate* unmanaged[Stdcall]<nint, Capabilities*, int>)Table(device)[3])(device, caps);
        internal static int EnumObjects(nint device, delegate* unmanaged[Stdcall]<ObjectInstance*, nint, int> callback, nint context) => ((delegate* unmanaged[Stdcall]<nint, delegate* unmanaged[Stdcall]<ObjectInstance*, nint, int>, nint, uint, int>)Table(device)[4])(device, callback, context, 0x1F);
        internal static int ReadEvents(nint device, ObjectData* events, uint* count) => ((delegate* unmanaged[Stdcall]<nint, uint, ObjectData*, uint*, uint, int>)Table(device)[10])(device, (uint)sizeof(ObjectData), events, count, 0);
        internal static int ForceCommand(nint device, uint command) => ((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(device)[22])(device, command);
        internal static int CreateEffect(nint device, Guid* type, Effect* effect, nint* result) => ((delegate* unmanaged[Stdcall]<nint, Guid*, Effect*, nint*, nint, int>)Table(device)[18])(device, type, effect, result, 0);
        internal static int UpdateEffect(nint effect, Effect* value, uint flags) => ((delegate* unmanaged[Stdcall]<nint, Effect*, uint, int>)Table(effect)[6])(effect, value, flags);
        internal static int StartEffect(nint effect) => ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Table(effect)[7])(effect, 1, 0);
        internal static void StopEffect(nint effect) => _ = ((delegate* unmanaged[Stdcall]<nint, int>)Table(effect)[8])(effect);
        internal static int GetObjectInfo(nint device, ObjectInstance* info, uint offset) => ((delegate* unmanaged[Stdcall]<nint, ObjectInstance*, uint, uint, int>)Table(device)[14])(device, info, offset, ByOffset);
        internal static int Poll(nint device) => ((delegate* unmanaged[Stdcall]<nint, int>)Table(device)[25])(device);
        internal static int SetJoystickFormat(nint device)
        {
            // SDL 的 DIJOYSTATE2 布局：8 个位置轴、4 个 POV、128 个按钮。
            ObjectDataFormat* objects = stackalloc ObjectDataFormat[164];
            Guid pov = new("A36D02F2-C9F3-11CF-BFC7-444553540000");
            const uint optionalAny = 0x80000000 | 0x00FFFF00;
            fixed (Guid* axes = AxisGuids)
            {
                for (int i = 0; i < 8; i++)
                {
                    objects[i] = new ObjectDataFormat
                    {
                        Guid = axes + i,
                        Offset = (uint)i * 4,
                        Type = optionalAny | 3,
                        Flags = 0x100
                    };
                }

                for (int i = 0; i < 4; i++)
                {
                    objects[8 + i] = new ObjectDataFormat
                    {
                        Guid = &pov,
                        Offset = 32 + (uint)i * 4,
                        Type = optionalAny | 0x10
                    };
                }

                for (int i = 0; i < 128; i++)
                {
                    objects[12 + i] = new ObjectDataFormat
                    {
                        Guid = null,
                        Offset = 48 + (uint)i,
                        Type = optionalAny | 0x0C
                    };
                }

                for (int aspect = 0; aspect < 3; aspect++)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        objects[140 + aspect * 8 + i] = new ObjectDataFormat
                        {
                            Guid = axes + i,
                            Offset = (uint)(176 + aspect * 32 + i * 4),
                            Type = optionalAny | 3,
                            Flags = (uint)(aspect + 2) << 8
                        };
                    }
                }

                DataFormat format = new()
                {
                    Size = (uint)sizeof(DataFormat),
                    ObjectSize = (uint)sizeof(ObjectDataFormat),
                    Flags = 1,
                    DataSize = (uint)sizeof(JoystickState),
                    ObjectCount = 164,
                    Objects = objects
                };
                return ((delegate* unmanaged[Stdcall]<nint, DataFormat*, int>)Table(device)[11])(device, &format);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceInstance
        {
            internal uint Size;
            internal Guid InstanceId;
            internal Guid ProductId;
            internal uint Type;
            internal fixed char InstanceName[260];
            internal fixed char ProductName[260];
            internal Guid ForceFeedbackDriver;
            internal ushort UsagePage;
            internal ushort Usage;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ObjectInstance
        {
            internal uint Size;
            internal Guid TypeId;
            internal uint Offset;
            internal uint Type;
            internal uint Flags;
            internal fixed char Name[260];
            internal uint MaximumForce;
            internal uint ForceResolution;
            internal ushort Collection;
            internal ushort Designator;
            internal ushort UsagePage;
            internal ushort Usage;
            internal uint Dimension;
            internal ushort Exponent;
            internal ushort ReportId;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyHeader
        {
            internal uint Size;
            internal uint HeaderSize;
            internal uint Object;
            internal uint How;
            internal static PropertyHeader Create(uint size, uint offset = 0, uint how = 0) => new()
            {
                Size = size,
                HeaderSize = 16,
                Object = offset,
                How = how
            };
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyRange
        {
            internal PropertyHeader Header;
            internal int Minimum;
            internal int Maximum;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyDword
        {
            internal PropertyHeader Header;
            internal uint Value;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PropertyPath
        {
            internal PropertyHeader Header;
            internal Guid ClassId;
            internal fixed char Path[260];
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JoystickState
        {
            internal fixed int Axes[8];
            internal fixed uint Hats[4];
            internal fixed byte Buttons[128];
            internal fixed int VelocityAccelerationForce[24];
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ObjectData
        {
            internal uint Offset, Data, Timestamp, Sequence;
            internal nuint Application;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Capabilities
        {
            internal uint Size, Flags, Type, Axes, Buttons, Hats, SamplePeriod, MinimumResolution, Firmware, Hardware, Driver;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Periodic
        {
            internal uint Magnitude;
            internal int Offset;
            internal uint Phase, Period;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Effect
        {
            internal uint Size, Flags, Duration, SamplePeriod, Gain, Trigger, TriggerRepeat, AxisCount;
            internal uint* Axes;
            internal int* Directions;
            internal nint Envelope;
            internal uint ParameterSize;
            internal void* Parameters;
            internal uint StartDelay;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ObjectDataFormat
        {
            internal Guid* Guid;
            internal uint Offset;
            internal uint Type;
            internal uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DataFormat
        {
            internal uint Size;
            internal uint ObjectSize;
            internal uint Flags;
            internal uint DataSize;
            internal uint ObjectCount;
            internal ObjectDataFormat* Objects;
        }
    }
}
