using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;
    using System.Buffers.Binary;

    // 参考 SDL release-3.4.16 SDL_hidapi_ps4.c，许可见 licenses/components/SDL-Input/SDL-License.txt。
    // 按 SDL 的有效 CRC 流计数、接收器时间戳与蓝牙空包保活处理输入。
    internal sealed class DualShock4HidGamepad : WindowsHidGamepad, IWindowsHidRumble
    {
        private string reportKind = "HID";
        private readonly SdlSonyDeviceProfile profile;
        private ushort lastTimestamp;
        private bool hasAccelerationSample;
        private ushort validCrcPackets;
        private bool enhancedBluetooth;
        private long nextTickle;
        private bool rumbleTouched;
        public bool SupportsRumble => this.profile.VibrationSupported && this.Transport.CanWrite;
        internal override string Name => (this.profile.OriginalSony ? "DualShock 4 " : "PS4-compatible ") + this.reportKind;
        // SDL 保留简单模式下的输入，兼容 8BitDo Zero 2 等只在状态变化时发包的设备。
        protected override bool ReportsOnlyChanges => !this.profile.Receiver;
        protected override bool KeepTransportWhileIdle => true;

        internal DualShock4HidGamepad(IWindowsHidTransport transport, SdlSonyDeviceProfile profile = null) : base(transport)
        {
            this.profile = profile ?? SdlSonyDeviceProfile.SonyPs4;
        }

        internal override bool TryDecode(ReadOnlySpan<byte> report, int id, out InputGamePadState state)
        {
            state = default;
            if (report.Length == 0)
            {
                return false;
            }

            if (report[0] == 0x01)
            {
                if (report.Length != 10 && report.Length < 64)
                {
                    return false;
                }

                if (this.profile.NaconTimestamp)
                {
                    if (report.Length < 64)
                    {
                        return false;
                    }

                    ushort timestamp = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(10, 2));
                    if (timestamp == this.lastTimestamp)
                    {
                        return false;
                    }

                    this.lastTimestamp = timestamp;
                    bool initialized = this.hasAccelerationSample;
                    this.hasAccelerationSample = report.Slice(19, 6).IndexOfAnyExcept((byte)0) >= 0;
                    if (!initialized)
                    {
                        return false;
                    }
                }

                if (report.Length >= 64 && (report[31] & 4) != 0)
                {
                    // SDL 把空槽报告视为无效，500 ms 没有有效报告后断开逻辑手柄。
                    return false;
                }

                ReadOnlySpan<byte> packet = report[1..];
                state = SdlHidInput.SonyState(id, packet, packet[4], packet[5], packet[7], packet[8]);
                if (report.Length == 10)
                {
                    this.enhancedBluetooth = false;
                }

                // DS4 v2 蓝牙也可能发送填充后的 0x01，不仅凭该报告 ID 推断 USB。
                this.reportKind = report.Length == 10 ? "simple report" : "full report";
                return true;
            }

            if (report[0] is >= 0x11 and <= 0x19 && report.Length >= 78 && (report[1] & 0x80) != 0)
            {
                bool valid = SdlHidInput.VerifyInputCrc(report[..78]);
                if (valid)
                {
                    this.validCrcPackets = unchecked((ushort)(this.validCrcPackets + 1));
                }
                else
                {
                    if (this.validCrcPackets > 0)
                    {
                        this.validCrcPackets--;
                    }

                    if (this.validCrcPackets >= 3)
                    {
                        return false;
                    }
                }

                ReadOnlySpan<byte> packet = report[3..];
                state = SdlHidInput.SonyState(id, packet, packet[4], packet[5], packet[7], packet[8]);
                this.enhancedBluetooth = true;
                this.reportKind = "Bluetooth full report";
                return true;
            }

            return false;
        }

        protected override bool UpdateTransport()
        {
            if (!this.enhancedBluetooth || !this.Transport.CanWrite || InputAge < 500 || Environment.TickCount64 < this.nextTickle)
            {
                return true;
            }

            this.nextTickle = Environment.TickCount64 + 500;
            Span<byte> packet = stackalloc byte[78];
            packet.Clear();
            packet[0] = 0x11;
            packet[1] = 0xC0;
            // SDL TickleBluetooth 的无 CRC 空包不改变马达/灯光，仅使系统蓝牙栈报告断线。
            _ = this.Transport.WriteOutput(packet, SdlHidOutputMerge.Never);
            return true;
        }

        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            if (!this.rumbleTouched && lowFrequency == 0 && highFrequency == 0)
            {
                return true;
            }

            this.rumbleTouched = true;
            bool success = this.Transport.WriteOutput(CreateRumbleReport(SonyConnection?.Bus == WindowsHidBus.Bluetooth, lowFrequency, highFrequency, this.profile.OriginalSony, this.profile.LightbarSupported));
            if (success && lowFrequency == 0 && highFrequency == 0)
            {
                this.rumbleTouched = false;
            }

            return success;
        }

        internal static byte[] CreateRumbleReport(bool bluetooth, ushort lowFrequency, ushort highFrequency, bool official = true, bool lightbar = false)
        {
            bool bluetoothReport = bluetooth && official;
            byte[] packet = new byte[bluetoothReport ? 78 : 32];
            packet[0] = bluetoothReport ? (byte)0x11 : (byte)0x05;
            // SDL：第三方必须同时设置马达、灯光和闪烁有效位；官方手柄可独立控制马达。
            packet[bluetoothReport ? 3 : 1] = official ? (byte)1 : (byte)7;
            if (bluetoothReport)
            {
                packet[1] = 0xC4;
            }

            int offset = bluetoothReport ? 6 : 4;
            packet[offset] = (byte)(highFrequency >> 8);
            packet[offset + 1] = (byte)(lowFrequency >> 8);
            if (!official && lightbar)
            {
                packet[offset + 4] = 0x40;
            } // 强制有效位包含 LED，使用 SDL 默认蓝色，避免误关灯。

            if (bluetooth)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(packet.Length - 4), SdlHidInput.Crc32(0xA2, packet.AsSpan(0, packet.Length - 4)));
            }

            return packet;
        }

        public override void Dispose()
        {
            try
            {
                this.Transport.FlushOutput();
                if (this.rumbleTouched)
                {
                    _ = SetRumble(0, 0);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                base.Dispose();
            }
        }
    }
}
