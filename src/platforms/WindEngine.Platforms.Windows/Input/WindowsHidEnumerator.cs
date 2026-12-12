namespace WindEngine.Platforms.Windows.Input
{
    using Microsoft.Win32.SafeHandles;
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.InteropServices;
    using System.Text;

    internal sealed record WindowsHidDescriptor(string Path, ushort Vendor, ushort Product, ushort Version, ushort UsagePage, ushort Usage);
    // 独立枚举当前存在的 HID 接口。SetupAPI 在旧 Windows 上也可用，不依赖 DirectInput 设备列表。
    internal static unsafe class WindowsHidEnumerator
    {
        internal static List<WindowsHidDescriptor> Enumerate()
        {
            List<WindowsHidDescriptor> result = [];
            Native.HidD_GetHidGuid(out Guid hid);
            nint devices = Native.SetupDiGetClassDevsW(&hid, null, 0, 0x12);
            if (devices == -1)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }

            HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (uint index = 0; ; index++)
                {
                    InterfaceData item = new()
                    {
                        Size = (uint)sizeof(InterfaceData)
                    };
                    if (!Native.SetupDiEnumDeviceInterfaces(devices, 0, &hid, index, &item))
                    {
                        if (Marshal.GetLastWin32Error() == 259)
                        {
                            break;
                        }

                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    }

                    _ = Native.SetupDiGetDeviceInterfaceDetailW(devices, &item, null, 0, out uint required, 0);
                    if (required < 8 || required > 65536)
                    {
                        continue;
                    }

                    byte[] detail = new byte[required];
                    fixed (byte* data = detail)
                    {
                        *(uint*)data = (uint)(IntPtr.Size == 8 ? 8 : 6);
                        DeviceInfoData deviceInfo = new()
                        {
                            Size = (uint)sizeof(DeviceInfoData)
                        };
                        if (!Native.SetupDiGetDeviceInterfaceDetailW(devices, &item, data, required, out _, (nint)(&deviceInfo)))
                        {
                            continue;
                        }

                        string path = DecodePath(detail);
                        if (path == null || !paths.Add(path))
                        {
                            continue;
                        }

                        string hardwareIds = ReadHardwareIds(devices, &deviceInfo);
                        WindowsHidDescriptor descriptor = DescribeInterface(path, hardwareIds, Describe);
                        if (descriptor != null)
                        {
                            result.Add(descriptor);
                        }
                    }
                }
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(devices);
            }

            return result;
        }

        internal static string DecodePath(ReadOnlySpan<byte> detail)
        {
            // Unicode 路径的偏移始终为 4，cbSize 在 x86/x64 下却不同。
            if (detail.Length < 6)
            {
                return null;
            }

            ReadOnlySpan<char> path = MemoryMarshal.Cast<byte, char>(detail.Slice(4, (detail.Length - 4) & ~1));
            int end = path.IndexOf('\0');
            return end > 0 ? new string(path[..end]) : null;
        }

        internal static WindowsHidDescriptor DescribeInterface(string path, string hardwareIds, Func<string, WindowsHidDescriptor> readDescriptor)
        {
            // SDL 排除 XInput 接口；保留缓存快路和系统鼠标/键盘过滤，避免查询无关输入驱动。
            if (path.Contains("&IG_", StringComparison.OrdinalIgnoreCase) || IsSystemInput(hardwareIds))
            {
                return null;
            }

            WindowsHidDescriptor cached = DescribeHardwareIds(path, hardwareIds);
            // 蓝牙 HID 路径可能使用 VID&..._PID&...，甚至不包含可解析的 VID/PID。
            // 与 SDL hid_enumerate 一样从 HidD_GetAttributes/HidP_GetCaps 查询，不用路径格式拦截兜底。
            return cached ?? readDescriptor(path);
        }

        private static WindowsHidDescriptor Describe(string path)
        {
            using SafeFileHandle file = Native.CreateFileW(path, 0, 3, 0, 3, 0, 0);
            if (file.IsInvalid)
            {
                return null;
            }

            Attributes attributes = new()
            {
                Size = (uint)sizeof(Attributes)
            };
            if (!Native.HidD_GetAttributes(file, &attributes))
            {
                return null;
            }

            if (!Native.HidD_GetPreparsedData(file, out nint preparsed))
            {
                return null;
            }

            try
            {
                Caps caps = default;
                int status = Native.HidP_GetCaps(preparsed, &caps);
                if (status < 0)
                {
                    return null;
                }

                return new WindowsHidDescriptor(path, attributes.Vendor, attributes.Product, attributes.Version, caps.UsagePage, caps.Usage);
            }
            finally
            {
                Native.HidD_FreePreparsedData(preparsed);
            }
        }

        private static string ReadHardwareIds(nint devices, DeviceInfoData* deviceInfo)
        {
            const uint hardwareIdProperty = 1; // SPDRP_HARDWAREID，HIDClass 不生成 Compatible IDs。
            _ = Native.SetupDiGetDeviceRegistryPropertyW(devices, deviceInfo, hardwareIdProperty, out _, null, 0, out uint required);
            if (required < 4 || required > 65536 || (required & 1) != 0)
            {
                return string.Empty;
            }

            byte[] buffer = new byte[required];
            fixed (byte* data = buffer)
            {
                if (!Native.SetupDiGetDeviceRegistryPropertyW(devices, deviceInfo, hardwareIdProperty, out uint type, data, required, out uint written) || type != 7 || written > required || (written & 1) != 0)
                {
                    return string.Empty;
                }

                return Encoding.Unicode.GetString(buffer, 0, (int)written);
            }
        }

        private static WindowsHidDescriptor DescribeHardwareIds(string path, string hardwareIds)
        {
            if (hardwareIds.Length < 2 || !hardwareIds.EndsWith("\0\0", StringComparison.Ordinal))
            {
                return null;
            }

            ushort vendor = 0, product = 0, version = 0, usagePage = 0, usage = 0;
            bool hasIdentity = false, hasUsage = false;
            foreach (string id in hardwareIds.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (id.StartsWith("HID\\VID_", StringComparison.OrdinalIgnoreCase) && TryReadHex(id, "VID_", out ushort nextVendor) && TryReadHex(id, "&PID_", out ushort nextProduct))
                {
                    vendor = nextVendor;
                    product = nextProduct;
                    hasIdentity = true;
                    if (TryReadHex(id, "&REV_", out ushort nextVersion))
                    {
                        version = nextVersion;
                    }
                }
                else if (id.StartsWith("HID_DEVICE_UP:", StringComparison.OrdinalIgnoreCase) && TryReadHex(id, "UP:", out usagePage) && TryReadHex(id, "_U:", out usage))
                {
                    hasUsage = true;
                }
            }

            // 保留所有 collection，Switch 2 等协议还需要同设备的专用 HID 接口。
            return hasIdentity && hasUsage ? new WindowsHidDescriptor(path, vendor, product, version, usagePage, usage) : null;
        }

        private static bool IsSystemInput(string hardwareIds)
        {
            foreach (string id in hardwareIds.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (id.Equals("HID_DEVICE_SYSTEM_MOUSE", StringComparison.OrdinalIgnoreCase) || id.Equals("HID_DEVICE_SYSTEM_KEYBOARD", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryReadHex(string id, string marker, out ushort value)
        {
            value = 0;
            int start = id.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return false;
            }

            start += marker.Length;
            int end = start + 4;
            return end <= id.Length && (end == id.Length || id[end] is '&' or '_') && ushort.TryParse(id.AsSpan(start, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        }

        internal static bool IsGamepadCollection(WindowsHidDescriptor device) => device.UsagePage == 1 && device.Usage is 4 or 5 or 8;
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData
        {
            internal uint Size;
            internal Guid ClassGuid;
            internal uint Flags;
            internal nint Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInfoData
        {
            internal uint Size;
            internal Guid ClassGuid;
            internal uint DevInst;
            internal nint Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Attributes
        {
            internal uint Size;
            internal ushort Vendor;
            internal ushort Product;
            internal ushort Version;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct Caps
        {
            [FieldOffset(0)]
            internal ushort Usage;
            [FieldOffset(2)]
            internal ushort UsagePage;
        }

        private static class Native
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            internal static extern void HidD_GetHidGuid(out Guid guid);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern nint SetupDiGetClassDevsW(Guid* guid, string enumerator, nint parent, uint flags);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool SetupDiEnumDeviceInterfaces(nint devices, nint devinfo, Guid* guid, uint index, InterfaceData* data);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool SetupDiGetDeviceInterfaceDetailW(nint devices, InterfaceData* data, byte* detail, uint size, out uint required, nint devinfo);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("setupapi.dll", ExactSpelling = true)]
            internal static extern bool SetupDiDestroyDeviceInfoList(nint devices);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("setupapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool SetupDiGetDeviceRegistryPropertyW(nint devices, DeviceInfoData* deviceInfo, uint property, out uint type, byte* buffer, uint size, out uint required);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetAttributes(SafeFileHandle file, Attributes* attributes);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetPreparsedData(SafeFileHandle file, out nint data);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_FreePreparsedData(nint data);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("hid.dll", ExactSpelling = true)]
            internal static extern int HidP_GetCaps(nint data, Caps* caps);
        }
    }
}
