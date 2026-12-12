using WindEngine.Platforms.Windows.Input.Sdl;
namespace WindEngine.Platforms.Windows.Input
{
    using Microsoft.Win32;
    using Microsoft.Win32.SafeHandles;
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Threading;

    internal interface IWindowsUsbCommands
    {
        bool WriteCommand(ReadOnlySpan<byte> data);
        int ReadReply(Span<byte> data, int timeout);
    }

    // 使用已绑定 WinUSB 的接口；不安装驱动。命令 Bulk 端点与手柄 Interrupt 输入独立。
    internal sealed unsafe class WindowsUsbGamepadTransport : IWindowsHidTransport, IWindowsUsbCommands
    {
        private readonly SafeFileHandle file;
        private readonly List<nint> handles;
        private readonly nint primary;
        private readonly nint commands;
        private readonly nint inputInterface;
        private readonly nint outputInterface;
        private readonly byte commandIn, commandOut, inputPipe, outputPipe;
        private readonly EventWaitHandle completed = new(false, EventResetMode.ManualReset);
        private readonly EventWaitHandle inputCompleted = new(false, EventResetMode.ManualReset);
        private NativeOverlapped* inputOverlapped;
        private byte* inputBuffer;
        private bool inputPending;
        private bool disposed;
        private IWindowsHidTransport hidInput;
        internal ushort Product { get; }
        internal bool NeedsHidInput => this.inputPipe == 0;
        public bool CanWrite => !this.disposed && (this.hidInput?.CanWrite == true || this.outputInterface != 0);

        private WindowsUsbGamepadTransport(SafeFileHandle file, List<nint> handles, nint commands, byte commandIn, byte commandOut, nint inputInterface, byte inputPipe, nint outputInterface, byte outputPipe, ushort product)
        {
            this.file = file;
            this.handles = handles;
            this.commands = commands;
            this.commandIn = commandIn;
            this.commandOut = commandOut;
            this.primary = handles[0];
            this.inputInterface = inputInterface;
            this.inputPipe = inputPipe;
            Product = product;
            this.outputInterface = outputInterface;
            this.outputPipe = outputPipe;
            if (inputPipe != 0)
            {
                try
                {
                    this.inputOverlapped = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
                    this.inputBuffer = (byte*)NativeMemory.AllocZeroed(64);
                    this.inputOverlapped->EventHandle = this.inputCompleted.SafeWaitHandle.DangerousGetHandle();
                }
                catch
                {
                    NativeMemory.Free(this.inputBuffer);
                    NativeMemory.Free(this.inputOverlapped);
                    this.completed.Dispose();
                    this.inputCompleted.Dispose();
                    throw;
                }
            }
        }

        internal static List<string> EnumerateSwitch2Paths()
        {
            // WinUSB interface GUID 由设备的 Microsoft OS 描述符/已安装驱动指定，不能假定只有一个固定 GUID。
            List<string> result = [];
            using RegistryKey classes = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceClasses");
            if (classes == null)
            {
                return result;
            }

            foreach (string className in classes.GetSubKeyNames())
            {
                if (!Guid.TryParse(className, out _))
                {
                    continue;
                }

                using RegistryKey group = classes.OpenSubKey(className);
                if (group == null)
                {
                    continue;
                }

                foreach (string name in group.GetSubKeyNames())
                {
                    if (name.StartsWith("##?#USB#", StringComparison.OrdinalIgnoreCase) && name.Contains("vid_057e&pid_", StringComparison.OrdinalIgnoreCase))
                    {
                        string path = @"\\?\" + name[4..];
                        if (PathProduct(path) != 0)
                        {
                            result.Add(path);
                        }
                    }
                }
            }

            return result;
        }

        internal static ushort PathProduct(string path)
        {
            int marker = path.IndexOf("vid_057e&pid_", StringComparison.OrdinalIgnoreCase);
            if (marker < 0 || path.Length < marker + 17 || !ushort.TryParse(path.AsSpan(marker + 13, 4), System.Globalization.NumberStyles.HexNumber, null, out ushort product))
            {
                return 0;
            }

            return product is 0x2066 or 0x2067 or 0x2069 or 0x2073 ? product : (ushort)0;
        }

        internal static WindowsUsbGamepadTransport Open(string path)
        {
            SafeFileHandle file = Native.CreateFileW(path, 0xC0000000, 3, 0, 3, 0x40000000, 0);
            List<nint> handles = [];
            bool transferred = false;
            try
            {
                if (file.IsInvalid || !Native.WinUsb_Initialize(file, out nint primary))
                {
                    return null;
                }

                handles.Add(primary);
                Span<byte> descriptor = stackalloc byte[18];
                fixed (byte* p = descriptor)
                {
                    if (!Native.WinUsb_GetDescriptor(primary, 1, 0, 0, p, 18, out uint count) || count != 18 || descriptor[8] != 0x7E || descriptor[9] != 5)
                    {
                        return null;
                    }
                }

                ushort product = (ushort)(descriptor[10] | descriptor[11] << 8);
                if (product is not (0x2066 or 0x2067 or 0x2069 or 0x2073))
                {
                    return null;
                }

                for (byte i = 0; i < 8; i++)
                {
                    if (!Native.WinUsb_GetAssociatedInterface(primary, i, out nint associated))
                    {
                        break;
                    }

                    handles.Add(associated);
                }

                nint commands = 0, input = 0, output = 0;
                byte bulkIn = 0, bulkOut = 0, interruptIn = 0, interruptOut = 0;
                foreach (nint handle in handles)
                {
                    if (!Native.WinUsb_QueryInterfaceSettings(handle, 0, out InterfaceDescriptor info))
                    {
                        continue;
                    }

                    for (byte i = 0; i < info.Endpoints; i++)
                    {
                        if (!Native.WinUsb_QueryPipe(handle, 0, i, out Pipe pipe))
                        {
                            continue;
                        }

                        if (info.Number == 1 && pipe.Type == 2)
                        {
                            commands = handle;
                            if ((pipe.Id & 128) != 0)
                            {
                                bulkIn = pipe.Id;
                            }
                            else
                            {
                                bulkOut = pipe.Id;
                            }
                        }

                        if (info.Number == 0 && pipe.Type == 3 && (pipe.Id & 128) != 0)
                        {
                            input = handle;
                            interruptIn = pipe.Id;
                        }

                        if (info.Number == 0 && pipe.Type == 3 && (pipe.Id & 128) == 0)
                        {
                            output = handle;
                            interruptOut = pipe.Id;
                        }
                    }

                    // libusb HIDAPI 无 Interrupt OUT 时在 HID 接口上用 SET_REPORT control transfer。
                    if (info.Number == 0)
                    {
                        output = handle;
                    }
                }

                if (commands == 0 || bulkIn == 0 || bulkOut == 0)
                {
                    return null;
                }

                WindowsUsbGamepadTransport transport = new(file, handles, commands, bulkIn, bulkOut, input, interruptIn, output, interruptOut, product);
                transferred = true;
                return transport;
            }
            catch (DllNotFoundException)
            {
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            finally
            {
                if (!transferred)
                {
                    foreach (nint handle in handles)
                    {
                        Native.WinUsb_Free(handle);
                    }

                    file.Dispose();
                }
            }
        }

        internal void AttachHidInput(IWindowsHidTransport input)
        {
            this.hidInput = input;
        }

        public int Read(Span<byte> data, int timeoutMilliseconds)
        {
            if (this.disposed)
            {
                return -1;
            }

            if (this.hidInput != null)
            {
                return this.hidInput.Read(data, timeoutMilliseconds);
            }

            if (this.inputPipe == 0 || data.Length < 64)
            {
                return -1;
            }

            uint count;
            if (!this.inputPending)
            {
                this.inputCompleted.Reset();
                if (Native.WinUsb_ReadPipe(this.inputInterface, this.inputPipe, this.inputBuffer, 64, out count, this.inputOverlapped))
                {
                    new ReadOnlySpan<byte>(this.inputBuffer, (int)count).CopyTo(data);
                    return (int)count;
                }

                if (Marshal.GetLastWin32Error() != 997)
                {
                    return -1;
                }

                this.inputPending = true;
            }

            // 与 HIDAPI 相同：无数据时保留请求，不对每次非阻塞读取执行 AbortPipe。
            if (!this.inputCompleted.WaitOne(Math.Max(0, timeoutMilliseconds)))
            {
                return 0;
            }

            this.inputPending = false;
            if (!Native.WinUsb_GetOverlappedResult(this.primary, this.inputOverlapped, out count, false))
            {
                return -1;
            }

            new ReadOnlySpan<byte>(this.inputBuffer, (int)count).CopyTo(data);
            return (int)count;
        }

        public bool Write(ReadOnlySpan<byte> data)
        {
            if (!CanWrite || data.Length is < 1 or > 64)
            {
                return false;
            }

            if (this.hidInput?.CanWrite == true)
            {
                return this.hidInput.Write(data);
            }

            if (this.outputPipe == 0)
            {
                return WriteControlReport(data);
            }

            Span<byte> copy = stackalloc byte[data.Length];
            data.CopyTo(copy);
            return Transfer(this.outputInterface, this.outputPipe, copy, true, 1000) == copy.Length;
        }

        public bool WriteCommand(ReadOnlySpan<byte> data)
        {
            Span<byte> copy = stackalloc byte[data.Length];
            data.CopyTo(copy);
            return Transfer(this.commands, this.commandOut, copy, true, 1000) == data.Length;
        }

        public int ReadReply(Span<byte> data, int timeout) => ReadReplyPackets(data, timeout, ReadReplyPacket);
        private int ReadReplyPacket(Span<byte> data, int timeout) => Transfer(this.commands, this.commandIn, data, false, timeout);
        internal delegate int UsbPacketReader(Span<byte> data, int timeout);
        internal static int ReadReplyPackets(Span<byte> data, int timeout, UsbPacketReader read)
        {
            int total = 0;
            while (total < data.Length)
            {
                int requested = Math.Min(64, data.Length - total);
                int count = read(data.Slice(total, requested), timeout);
                if (count < 0 || count > requested)
                {
                    return -1;
                }

                total += count;
                if (count < requested)
                {
                    break;
                } // 短包结束回复，不能继续读走下一条命令的应答。
            }

            return total;
        }

        private bool WriteControlReport(ReadOnlySpan<byte> data)
        {
            // WinUSB 对 control transfer 支持同步 PIPE_TRANSFER_TIMEOUT；与 libusb 一样为 1000 ms。
            uint timeout = 1000;
            if (!Native.WinUsb_SetPipePolicy(this.outputInterface, 0, 3, sizeof(uint), &timeout))
            {
                return false;
            }

            SetupPacket setup = new()
            {
                RequestType = 0x21,
                Request = 9,
                Value = (ushort)(0x0200 | data[0]),
                Index = 0,
                Length = (ushort)data.Length
            };
            fixed (byte* buffer = data)
            {
                return Native.WinUsb_ControlTransfer(this.outputInterface, setup, buffer, (uint)data.Length, out _, null);
            }
        }

        private int Transfer(nint handle, byte pipe, Span<byte> data, bool write, int timeout)
        {
            if (this.disposed)
            {
                return -1;
            }

            this.completed.Reset();
            NativeOverlapped overlapped = default;
            overlapped.EventHandle = this.completed.SafeWaitHandle.DangerousGetHandle();
            fixed (byte* buffer = data)
            {
                bool success = write ? Native.WinUsb_WritePipe(handle, pipe, buffer, (uint)data.Length, out uint count, &overlapped) : Native.WinUsb_ReadPipe(handle, pipe, buffer, (uint)data.Length, out count, &overlapped);
                if (success)
                {
                    return (int)count;
                }

                if (Marshal.GetLastWin32Error() != 997)
                {
                    return -1;
                }

                // WinUSB 要求用 WinUsb_Initialize 返回的主句柄查询完成，不能传关联接口句柄。
                if (this.completed.WaitOne(Math.Max(1, timeout)))
                {
                    return Native.WinUsb_GetOverlappedResult(this.primary, &overlapped, out count, false) ? (int)count : -1;
                }

                Native.WinUsb_AbortPipe(handle, pipe);
                _ = Native.WinUsb_GetOverlappedResult(this.primary, &overlapped, out _, true);
                return -1; // libusb 的 bulk 超时是错误，不能作为成功的零长度回复。
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            if (this.inputPending)
            {
                _ = Native.WinUsb_AbortPipe(this.inputInterface, this.inputPipe);
                _ = Native.WinUsb_GetOverlappedResult(this.primary, this.inputOverlapped, out _, true);
                this.inputPending = false;
            }

            this.hidInput?.Dispose();
            this.hidInput = null;
            foreach (nint handle in this.handles)
            {
                Native.WinUsb_Free(handle);
            }

            this.handles.Clear();
            this.file.Dispose();
            this.completed.Dispose();
            this.inputCompleted.Dispose();
            NativeMemory.Free(this.inputBuffer);
            NativeMemory.Free(this.inputOverlapped);
            this.inputBuffer = null;
            this.inputOverlapped = null;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct InterfaceDescriptor
        {
            internal byte Length, Type, Number, Alternate, Endpoints, Class, Subclass, Protocol, Index;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct SetupPacket
        {
            internal byte RequestType, Request;
            internal ushort Value, Index, Length;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Pipe
        {
            internal int Type;
            internal byte Id;
            internal ushort MaximumPacketSize;
            internal byte Interval;
        }

        private static class Native
        {
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_SetPipePolicy(nint handle, byte pipe, uint policy, uint length, void* value);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_ControlTransfer(nint handle, SetupPacket setup, byte* data, uint length, out uint count, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
            internal static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_Initialize(SafeFileHandle file, out nint handle);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_Free(nint handle);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_GetAssociatedInterface(nint handle, byte index, out nint associated);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_GetDescriptor(nint handle, byte type, byte index, ushort language, byte* data, uint length, out uint count);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_QueryInterfaceSettings(nint handle, byte alternate, out InterfaceDescriptor descriptor);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_QueryPipe(nint handle, byte alternate, byte index, out Pipe pipe);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_ReadPipe(nint handle, byte pipe, byte* data, uint length, out uint count, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_WritePipe(nint handle, byte pipe, byte* data, uint length, out uint count, NativeOverlapped* overlapped);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true)]
            internal static extern bool WinUsb_AbortPipe(nint handle, byte pipe);
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport("winusb.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern bool WinUsb_GetOverlappedResult(nint handle, NativeOverlapped* overlapped, out uint count, bool wait);
        }
    }
}
