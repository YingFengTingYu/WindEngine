namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using System.Runtime.InteropServices;

    internal enum WindowsHidBus
    {
        Unknown,
        Usb,
        Bluetooth
    }

    // 参考 SDL HIDAPI Windows 的 hid_internal_detect_bus_type，通过设备父节点查询总线。
    // 只查 HID 的直接父节点；继续向上可能把蓝牙适配器的 USB 总线误当成手柄连接。
    internal static unsafe class WindowsHidDeviceInfo
    {
        internal static Guid ReadContainer(string path)
        {
            try
            {
                PropertyKey instanceKey = new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);
                PropertyKey containerKey = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
                char* buffer = stackalloc char[1024];
                uint length = 2048;
                if (Native.CM_Get_Device_Interface_PropertyW(path, &instanceKey, out uint type, (byte*)buffer, ref length, 0) != 0 || type != 18 || length < 2 || length > 2048 || (length & 1) != 0)
                {
                    return Guid.Empty;
                }

                string instance = new string(buffer, 0, (int)length / 2).TrimEnd('\0');
                if (Native.CM_Locate_DevNodeW(out uint node, instance, 0) != 0)
                {
                    return Guid.Empty;
                }

                Guid container = default;
                length = 16;
                return Native.CM_Get_DevNode_PropertyW(node, &containerKey, out type, (byte*)&container, ref length, 0) == 0 && type == 13 && length == 16 ? container : Guid.Empty;
            }
            catch (EntryPointNotFoundException)
            {
                return Guid.Empty;
            }
            catch (DllNotFoundException)
            {
                return Guid.Empty;
            }
        }

        internal static WindowsHidBus ReadBus(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return WindowsHidBus.Unknown;
            }

            try
            {
                PropertyKey instanceKey = new(new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"), 256);
                PropertyKey compatibleKey = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 4);
                char* buffer = stackalloc char[4096];
                uint bytes = 8192;
                if (Native.CM_Get_Device_Interface_PropertyW(path, &instanceKey, out uint type, (byte*)buffer, ref bytes, 0) != 0 || type != 18 || bytes < 2 || bytes > 8192 || (bytes & 1) != 0)
                {
                    return WindowsHidBus.Unknown;
                }

                string instance = new string(buffer, 0, (int)bytes / 2).TrimEnd('\0');
                if (instance.Length == 0 || instance.Contains('\0') || Native.CM_Locate_DevNodeW(out uint node, instance, 0) != 0 || Native.CM_Get_Parent(out uint parent, node, 0) != 0)
                {
                    return WindowsHidBus.Unknown;
                }

                bytes = 8192;
                if (Native.CM_Get_DevNode_PropertyW(parent, &compatibleKey, out type, (byte*)buffer, ref bytes, 0) != 0 || type != 0x2012 || bytes < 4 || bytes > 8192 || (bytes & 1) != 0)
                {
                    return WindowsHidBus.Unknown;
                }

                return ClassifyCompatibleIds(new ReadOnlySpan<char>(buffer, (int)bytes / 2));
            }
            catch (EntryPointNotFoundException)
            {
                return WindowsHidBus.Unknown;
            }
            catch (DllNotFoundException)
            {
                return WindowsHidBus.Unknown;
            }
        }

        internal static WindowsHidBus ClassifyCompatibleIds(ReadOnlySpan<char> ids)
        {
            // 属性必须是有双 NUL 结尾的 MULTI_SZ；不从任意路径、产品名或报告长度猜测。
            if (ids.Length < 2 || ids[^1] != '\0' || ids[^2] != '\0')
            {
                return WindowsHidBus.Unknown;
            }

            while (ids.Length > 0 && ids[0] != '\0')
            {
                int end = ids.IndexOf('\0');
                ReadOnlySpan<char> id = ids[..end];
                if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
                {
                    return WindowsHidBus.Usb;
                }

                if (id.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) || id.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase))
                {
                    return WindowsHidBus.Bluetooth;
                }

                ids = ids[(end + 1)..];
            }

            return WindowsHidBus.Unknown;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey(Guid format, uint id)
        {
            internal Guid Format = format;
            internal uint Id = id;
        }

        private static class Native
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
            internal static extern uint CM_Get_Device_Interface_PropertyW(string path, PropertyKey* key, out uint type, byte* data, ref uint size, uint flags);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
            internal static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("cfgmgr32.dll", ExactSpelling = true)]
            internal static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("cfgmgr32.dll", ExactSpelling = true)]
            internal static extern uint CM_Get_DevNode_PropertyW(uint node, PropertyKey* key, out uint type, byte* data, ref uint size, uint flags);
        }
    }
}
