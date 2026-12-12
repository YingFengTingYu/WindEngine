using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using WindEngine;
    using System;
    using System.Buffers.Binary;

    internal enum SwitchControllerKind : byte
    {
        JoyConLeft = 1,
        JoyConRight = 2,
        Pro = 3,
        LicensedPro = 6,
        HvcLeft = 7,
        HvcRight = 8,
        NesLeft = 9,
        NesRight = 10,
        Snes = 11,
        N64 = 12,
        Genesis = 13
    }

    // 原装 Pro/Joy-Con USB/蓝牙输入协议。参考 SDL release-3.4.16 的 SDL_hidapi_switch.c；
    // 本文件为独立 C# 实现，上游许可见 DirectInputMapping.cs。只读摇杆校准，不写 SPI。
    internal sealed class SwitchProHidGamepad : IWindowsJoyCon, IWindowsHidRumble
    {
        private readonly IWindowsHidTransport transport;
        private readonly bool chargingGrip;
        private readonly Func<long> getTicks;
        private readonly byte[] input = new byte[4096];
        private readonly Calibration[] calibration = [Calibration.Default, Calibration.Default, Calibration.Default, Calibration.Default];
        private byte sequence;
        private InputGamePadState lastState;
        private long lastReportTime;
        private byte initialInputMode;
        private bool simpleMode;
        private bool identityPrepared;
        private bool initialized;
        private bool rumbleTouched;
        private const int RumbleWriteInterval = 30;
        private long lastRumbleWrite = -RumbleWriteInterval;
        private bool rumblePending;
        private bool rumbleZeroPending;
        private uint pendingRumble;
        private readonly byte[] rumbleData = [0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40];
        private bool CanRumble => this.transport.CanWrite && Kind is SwitchControllerKind.Pro or SwitchControllerKind.LicensedPro or SwitchControllerKind.JoyConLeft or SwitchControllerKind.JoyConRight;
        public bool SupportsRumble => this.initialized && CanRumble;
        public int RumbleRefreshMilliseconds => 50;

        private byte[] initialSimpleReport;
        private readonly int[] simpleBelow = [16384, 16384, 16384, 16384];
        private readonly int[] simpleAbove = [16383, 16383, 16383, 16383];
        internal bool IsBluetooth { get; private set; }
        public SwitchControllerKind Kind { get; private set; }
        internal string SourcePath { get; set; }
        internal ulong DeviceAddress { get; private set; }
        internal bool HasBluetoothIdentity => IsBluetooth && DeviceAddress != 0;

        internal bool CanReplaceWith(SwitchProHidGamepad candidate) => HasBluetoothIdentity && !candidate.IsBluetooth && DeviceAddress == candidate.DeviceAddress && Kind == candidate.Kind;
        public bool SlPressed { get; private set; }
        public bool SrPressed { get; private set; }

        internal SwitchProHidGamepad(IWindowsHidTransport transport, SwitchControllerKind kind = SwitchControllerKind.Pro, bool chargingGrip = false, Func<long> getTicks = null)
        {
            this.transport = transport;
            this.chargingGrip = chargingGrip;
            this.getTicks = getTicks ?? (() => Environment.TickCount64);
            Kind = kind;
        }

        internal bool Initialize()
        {
            if (!this.identityPrepared && !PrepareIdentity())
            {
                return false;
            }

            if (!IsBluetooth && !SetupUsb())
            {
                return false;
            }

            this.initialized = InitializeFullReports();
            if (this.initialized && this.simpleMode && this.initialSimpleReport != null)
            {
                _ = TryDecode(this.initialSimpleReport, 0, out this.lastState);
            }

            return this.initialized;
        }

        // SDL ReadJoyConControllerType：先确认 057E:2009 的实际类型，再决定 Pro 或 Joy-Con 布局。
        // 身份查询与完整初始化分开，避免为已有同侧或无关 Pro 重发握手/模式命令。
        internal bool PrepareIdentity(bool detectProAlias = false, bool readAddress = false, bool detectClassic = false)
        {
            if (this.identityPrepared)
            {
                return true;
            }

            // SDL 默认保留 Pro 蓝牙的简单报告：它不需要开启增强模式，也没有周期心跳。
            int initial = this.transport.Read(this.input, 0);
            if (initial < 0)
            {
                return false;
            }

            RememberInitialMode(initial);
            bool simpleBluetoothReport = initial >= 12 && this.input[0] == 0x3F;
            if (simpleBluetoothReport)
            {
                this.initialSimpleReport = this.input.AsSpan(0, initial).ToArray();
            }

            if (!detectProAlias && !readAddress && Kind == SwitchControllerKind.Pro && simpleBluetoothReport)
            {
                IsBluetooth = true;
                this.identityPrepared = true;
                return true;
            }

            // Joy-Con 简单模式会把摇杆变成方向键，须切到完整报告才能使用模拟摇杆。
            if (this.chargingGrip)
            {
                // 握把永远是 USB。空槽仍会枚举接口，但不能注册成已连接的 Joy-Con。
                if (!Proprietary(0x01, true) || this.replyLength < 10 || this.input[3] != (byte)Kind)
                {
                    return false;
                }

                IsBluetooth = false;
            }
            else
            {
                IsBluetooth = simpleBluetoothReport || !Proprietary(0x01, true);
            }

            if (!IsBluetooth)
            {
                DeviceAddress = ReadDeviceAddress(this.input.AsSpan(0, this.replyLength));
            }

            if (!IsBluetooth && (detectProAlias || detectClassic) && this.replyLength >= 10 && !AdoptReportedKind(this.input[3], detectClassic))
            {
                return false;
            }

            if (IsBluetooth)
            {
                bool hasInfo = Subcommand(0x02, []) && this.replyLength >= 18;
                if ((detectProAlias || readAddress) && !hasInfo && simpleBluetoothReport && Kind == SwitchControllerKind.Pro)
                {
                    // SDL 对无法读取身份的 Pro 使用 PID 回退；已收到的简单输入不能在查询期间丢失。
                    this.identityPrepared = true;
                    return true;
                }

                if (!hasInfo || ((detectProAlias || detectClassic) ? !AdoptReportedKind(this.input[17], detectClassic) : this.input[17] != (byte)Kind))
                {
                    return false;
                }

                DeviceAddress = ReadDeviceAddress(this.input.AsSpan(0, this.replyLength));
            }

            this.identityPrepared = true;
            return true;
        }

        internal static ulong ReadDeviceAddress(ReadOnlySpan<byte> report)
        {
            ulong address = 0;
            if (report.Length >= 10 && report[0] == 0x81 && report[1] == 1)
            {
                // SDL BReadDeviceInfo：USB Status 的 MAC 与蓝牙设备信息的字节顺序相反。
                for (int i = 9; i >= 4; i--)
                {
                    address = (address << 8) | report[i];
                }
            }
            else if (report.Length >= 25 && report[0] == 0x21 && report[14] == 2 && (report[13] & 0x80) != 0)
            {
                for (int i = 19; i < 25; i++)
                {
                    address = (address << 8) | report[i];
                }
            }

            return address == 0xFFFFFFFFFFFF ? 0 : address;
        }

        private bool AdoptReportedKind(byte kind, bool classic = false)
        {
            if (kind == 0)
            {
                return true;
            } // 上游 Unknown 使用已知 PID 回退。

            if (classic && kind == 3 && Kind == SwitchControllerKind.N64)
            {
                return true;
            }

            if (classic && kind is >= 7 and <= 13)
            {
                Kind = (SwitchControllerKind)kind;
                return true;
            }

            if (kind == 6)
            {
                Kind = SwitchControllerKind.LicensedPro;
                return true;
            }

            if (kind is >= 1 and <= 3)
            {
                Kind = (SwitchControllerKind)kind;
                return true;
            }

            return false;
        }

        private bool InitializeFullReports()
        {
            byte[] user = ReadCalibration(0x8010, 22);
            bool leftUser = user != null && user[0] == 0xB2 && user[1] == 0xA1;
            bool rightUser = user != null && user[11] == 0xB2 && user[12] == 0xA1;
            if (leftUser)
            {
                ApplyCalibration(user.AsSpan(2, 9), 0);
            }

            if (rightUser)
            {
                ApplyCalibration(user.AsSpan(13, 9), 1);
            }

            if (!leftUser || !rightUser)
            {
                byte[] factory = ReadCalibration(0x603D, 18);
                if (factory == null)
                {
                    return false;
                }

                if (!leftUser)
                {
                    ApplyCalibration(factory.AsSpan(0, 9), 0);
                }

                if (!rightUser)
                {
                    ApplyCalibration(factory.AsSpan(9, 9), 1);
                }
            }

            EnableVibration();
            // SDL 保留现有报告模式；未知蓝牙模式默认为简单报告，Joy-Con 和 USB 使用完整报告。
            byte mode = this.initialInputMode != 0 ? this.initialInputMode : IsBluetooth ? (byte)0x3F : (byte)0x30;
            if (Kind is SwitchControllerKind.JoyConLeft or SwitchControllerKind.JoyConRight || (!IsBluetooth && mode == 0x3F))
            {
                mode = 0x30;
            }

            this.simpleMode = mode == 0x3F;
            // SDL 的 UpdateInputMode 不以 ACK 成功作为打开条件；实际模式随后由输入报告确认。
            if (mode != this.initialInputMode)
            {
                _ = Subcommand(0x03, [mode]);
            }

            this.lastReportTime = this.getTicks();
            return true;
        }

        private void EnableVibration()
        {
            if (!CanRumble)
            {
                return;
            }

            // SDL 在打开时启用，保持中立马达数据；缺失 ACK 不阻止后续震动或输入。
            // 不把握手放进游戏的震动时长内，否则等待应答就可能耗尽一次短效果。
            _ = Subcommand(0x48, [1]);
        }

        private bool SetupUsb()
        {
            if (!Proprietary(0x02, true))
            {
                return false;
            }

            // SDL BTrySetupUSB：8BitDo M30/SF30 Pro 不应答提速，充电握把右侧可能不应答第二次握手。
            // 第一次握手和 ForceUSB 仍必须成功，避免吞掉整个设备的通信失败。
            _ = Proprietary(0x03, true);
            _ = Proprietary(0x02, true);
            return Proprietary(0x04, false);
        }

        private bool Proprietary(byte command, bool wait)
        {
            Span<byte> output = stackalloc byte[64];
            output.Clear();
            output[0] = 0x80;
            output[1] = command;
            for (int attempt = 0; attempt < (this.chargingGrip ? 20 : 5); attempt++)
            {
                if (!this.transport.Write(output[..(IsBluetooth ? 49 : 64)]))
                {
                    continue;
                }

                if (!wait || WaitForReply(0x81, command))
                {
                    return true;
                }
            }

            return false;
        }

        private bool Subcommand(byte command, ReadOnlySpan<byte> data)
        {
            Span<byte> output = stackalloc byte[64];
            for (int attempt = 0; attempt < (this.chargingGrip ? 20 : 5); attempt++)
            {
                output.Clear();
                output[0] = 0x01;
                output[1] = (byte)(this.sequence++ & 0x0F);
                // 子命令保留当前马达状态；初始化时为中立编码，启用马达不产生震动。
                this.rumbleData.CopyTo(output[2..]);
                if (Kind == SwitchControllerKind.N64)
                {
                    output.Slice(2, 8).Clear();
                }

                output[10] = command;
                data.CopyTo(output[11..]);
                if (this.transport.Write(output[..(IsBluetooth ? 49 : 64)]) && WaitForReply(0x21, command, data))
                {
                    return true;
                }
            }

            return false;
        }

        private int replyLength;
        private bool WaitForReply(byte reportId, byte command, ReadOnlySpan<byte> request = default)
        {
            long deadline = Environment.TickCount64 + 100;
            do
            {
                int count = this.transport.Read(this.input, (int)Math.Max(1, deadline - Environment.TickCount64));
                if (count < 0)
                {
                    return false;
                }

                RememberInitialMode(count);
                if (count >= 12 && this.input[0] == 0x3F)
                {
                    this.initialSimpleReport = this.input.AsSpan(0, count).ToArray();
                }

                if (this.initialized && TryDecode(this.input.AsSpan(0, count), 0, out InputGamePadState decoded))
                {
                    // 等待震动启用 ACK 时也保存输入，不能吞掉简单模式仅发送一次的松键报告。
                    this.lastState = decoded;
                    this.lastReportTime = this.getTicks();
                }

                if (count >= 2 && this.input[0] == reportId && (reportId == 0x81 ? this.input[1] == command : count >= 15 && this.input[14] == command && (this.input[13] & 0x80) != 0))
                {
                    if (reportId == 0x21 && command == 0x10 && (count < 20 || request.Length != 5 || !this.input.AsSpan(15, 5).SequenceEqual(request)))
                    {
                        continue;
                    }

                    this.replyLength = count;
                    return true;
                }
            }
            while (Environment.TickCount64 < deadline);
            return false;
        }

        private void RememberInitialMode(int length)
        {
            if (this.initialInputMode == 0 && length > 0 && this.input[0] is 0x30 or 0x31 or 0x3F)
            {
                this.initialInputMode = this.input[0];
            }
        }

        private byte[] ReadCalibration(uint address, byte length)
        {
            Span<byte> request = stackalloc byte[5];
            BinaryPrimitives.WriteUInt32LittleEndian(request, address);
            request[4] = length;
            // SDL 对工厂区地址不匹配最多重试三次，不能把上一次 SPI 请求的迟到应答用作本次校准。
            for (int attempt = 0; attempt < (address == 0x603D ? 4 : 1); attempt++)
            {
                if (!Subcommand(0x10, request))
                {
                    return null;
                }

                if (this.replyLength >= 20 + length && this.input[19] == length && BinaryPrimitives.ReadUInt32LittleEndian(this.input.AsSpan(15, 4)) == address)
                {
                    return this.input.AsSpan(20, length).ToArray();
                }
            }

            return null;
        }

        internal void ApplyCalibration(ReadOnlySpan<byte> data, int stick)
        {
            if (data.Length != 9 || (uint)stick > 1)
            {
                return;
            }

            int center = stick == 0 ? 3 : 0;
            int below = stick == 0 ? 6 : 3;
            int above = stick == 0 ? 0 : 6;
            for (int axis = 0; axis < 2; axis++)
            {
                int c = Unpack(data.Slice(center), axis);
                int min = Unpack(data.Slice(below), axis);
                int max = Unpack(data.Slice(above), axis);
                // SDL 按字段替换 SPI 未初始化的 0xFFF，保留同轴其余有效校准值。
                if (c == 4095)
                {
                    c = 2048;
                }

                if (min == 4095)
                {
                    min = (int)(c * 0.7f);
                }

                if (max == 4095)
                {
                    max = (int)(c * 0.7f);
                }

                if (c > 0 && c < 4095 && min > 0 && min < 4095 && max > 0 && max < 4095)
                {
                    this.calibration[stick * 2 + axis] = new Calibration(c, min, max);
                }
            }
        }

        public bool ReadState(int deviceId, out InputGamePadState state)
        {
            if (!this.transport.TryBeginUpdate())
            {
                state = this.lastState with
                {
                    DeviceId = deviceId
                };
                return true;
            }

            try
            {
                return ReadStateLocked(deviceId, out state);
            }
            finally
            {
                this.transport.EndUpdate();
            }
        }

        private bool ReadStateLocked(int deviceId, out InputGamePadState state)
        {
            for (int i = 0; i < 64; i++)
            {
                // SDL Switch 连尚未开始的输出也互斥，避免读写同时作用于蓝牙连接。
                int count = this.transport.PendingOutput == 0 ? this.transport.Read(this.input, 0) : 0;
                if (count < 0)
                {
                    state = default;
                    return false;
                }

                if (count == 0)
                {
                    break;
                }

                this.lastReportTime = this.getTicks();
                if (TryDecode(this.input.AsSpan(0, count), deviceId, out InputGamePadState decoded))
                {
                    this.lastState = decoded;
                    this.lastReportTime = this.getTicks();
                }
            }

            long now = this.getTicks();
            // SDL 在输入更新时发送排队的震动/停止，不能为 30 ms 的输出节流阻塞输入线程。
            _ = SendPendingRumble(now);
            if (!IsBluetooth && !this.chargingGrip && now - this.lastReportTime >= 100)
            {
                // Steam 可能把 USB 手柄恢复成不主动报告的模式，SDL 在静默 100 ms 后尝试恢复。
                _ = Proprietary(0x04, false);
            }

            // 简单模式只在状态变化时发包，空闲不是断线；Read 的设备移除错误负责断开。
            state = this.lastState.IsConnected ? this.lastState with
            {
                DeviceId = deviceId
            }

            : default;
            return !IsBluetooth || this.simpleMode || now - this.lastReportTime < 3000;
        }

        internal bool TryDecode(ReadOnlySpan<byte> report, int deviceId, out InputGamePadState state)
        {
            state = default;
            if (Kind is not (SwitchControllerKind.JoyConLeft or SwitchControllerKind.JoyConRight) && report.Length >= 12 && report[0] == 0x3F)
            {
                this.simpleMode = true;
                byte face = report[1];
                byte simpleShared = report[2];
                InputGamePadButtons simpleButtons = InputGamePadButtons.None;
                if ((face & 1) != 0)
                {
                    simpleButtons |= InputGamePadButtons.A;
                }

                if ((face & 2) != 0)
                {
                    simpleButtons |= InputGamePadButtons.B;
                }

                if ((face & 4) != 0)
                {
                    simpleButtons |= InputGamePadButtons.X;
                }

                if ((face & 8) != 0)
                {
                    simpleButtons |= InputGamePadButtons.Y;
                }

                if ((face & 0x10) != 0)
                {
                    simpleButtons |= InputGamePadButtons.LeftShoulder;
                }

                if ((face & 0x20) != 0)
                {
                    simpleButtons |= InputGamePadButtons.RightShoulder;
                }

                if ((simpleShared & 4) != 0) simpleButtons |= InputGamePadButtons.LeftStick;
                if ((simpleShared & 8) != 0) simpleButtons |= InputGamePadButtons.RightStick;
                if ((simpleShared & 1) != 0)
                {
                    simpleButtons |= InputGamePadButtons.Back;
                }

                if ((simpleShared & 2) != 0)
                {
                    simpleButtons |= InputGamePadButtons.Start;
                }

                if (report[3] < 8)
                {
                    simpleButtons |= DirectInputMapping.MapHat((uint)report[3] * 4500);
                }

                Span<float> sticks = stackalloc float[4];
                for (int i = 0; i < 4; i++)
                {
                    int raw = BinaryPrimitives.ReadUInt16LittleEndian(report.Slice(4 + i * 2, 2)) - 32768;
                    if (raw < 0)
                    {
                        this.simpleBelow[i] = Math.Max(this.simpleBelow[i], -raw);
                    }
                    else
                    {
                        this.simpleAbove[i] = Math.Max(this.simpleAbove[i], raw);
                    }

                    sticks[i] = raw / (float)(raw < 0 ? this.simpleBelow[i] : this.simpleAbove[i]);
                }

                state = new InputGamePadState(deviceId, simpleButtons, new InputPoint(sticks[0], -sticks[1]), (face & 0x40) != 0 ? 1 : 0, ((face | simpleShared) & 0x80) != 0 ? 1 : 0, new InputPoint(sticks[2], -sticks[3]));
                state = ApplyClassicLabels(state);
                return true;
            }

            // SDL 同时从 0x30 和带 MCU 扩展区的 0x31 读取相同的基础输入前缀。
            if (report.Length < 13 || report[0] is not (0x30 or 0x31))
            {
                return false;
            }

            this.simpleMode = false;
            byte right = report[3];
            byte shared = report[4];
            byte left = report[5];
            byte rail = Kind == SwitchControllerKind.JoyConLeft ? left : Kind == SwitchControllerKind.JoyConRight ? right : (byte)0;
            SlPressed = (rail & 0x20) != 0;
            SrPressed = (rail & 0x10) != 0;
            InputGamePadButtons buttons = InputGamePadButtons.None;
            if ((right & 0x04) != 0)
            {
                buttons |= InputGamePadButtons.A;
            }

            if ((right & 0x08) != 0)
            {
                buttons |= InputGamePadButtons.B;
            }

            if ((right & 0x01) != 0)
            {
                buttons |= InputGamePadButtons.X;
            }

            if ((right & 0x02) != 0)
            {
                buttons |= InputGamePadButtons.Y;
            }

            if ((right & 0x40) != 0)
            {
                buttons |= InputGamePadButtons.RightShoulder;
            }

            if ((left & 0x40) != 0)
            {
                buttons |= InputGamePadButtons.LeftShoulder;
            }

            if ((shared & 8) != 0) buttons |= InputGamePadButtons.LeftStick;
            if ((shared & 4) != 0) buttons |= InputGamePadButtons.RightStick;
            if ((shared & 1) != 0)
            {
                buttons |= InputGamePadButtons.Back;
            }

            if ((shared & 2) != 0)
            {
                buttons |= InputGamePadButtons.Start;
            }

            if ((left & 1) != 0)
            {
                buttons |= InputGamePadButtons.DPadDown;
            }

            if ((left & 2) != 0)
            {
                buttons |= InputGamePadButtons.DPadUp;
            }

            if ((left & 4) != 0)
            {
                buttons |= InputGamePadButtons.DPadRight;
            }

            if ((left & 8) != 0)
            {
                buttons |= InputGamePadButtons.DPadLeft;
            }

            state = new InputGamePadState(deviceId, buttons, new InputPoint(this.calibration[0].Normalize(Unpack(report[6..], 0)), this.calibration[1].Normalize(Unpack(report[6..], 1))), (left & 0x80) != 0 ? 1f : 0f, (right & 0x80) != 0 ? 1f : 0f, new InputPoint(this.calibration[2].Normalize(Unpack(report[9..], 0)), this.calibration[3].Normalize(Unpack(report[9..], 1))));
            state = ApplyClassicLabels(state);
            return true;
        }

        private InputGamePadState ApplyClassicLabels(InputGamePadState state)
        {
            if (Kind is not (SwitchControllerKind.HvcLeft or SwitchControllerKind.HvcRight or SwitchControllerKind.NesLeft or SwitchControllerKind.NesRight or SwitchControllerKind.N64 or SwitchControllerKind.Genesis))
            {
                return state;
            }

            InputGamePadButtons buttons = state.Buttons & ~(InputGamePadButtons.A | InputGamePadButtons.B | InputGamePadButtons.X | InputGamePadButtons.Y);
            if ((state.Buttons & InputGamePadButtons.A) != 0)
            {
                buttons |= InputGamePadButtons.B;
            }

            if ((state.Buttons & InputGamePadButtons.B) != 0)
            {
                buttons |= InputGamePadButtons.A;
            }

            if ((state.Buttons & InputGamePadButtons.X) != 0)
            {
                buttons |= InputGamePadButtons.Y;
            }

            if ((state.Buttons & InputGamePadButtons.Y) != 0)
            {
                buttons |= InputGamePadButtons.X;
            }

            return state with
            {
                Buttons = buttons
            };
        }

        private static int Unpack(ReadOnlySpan<byte> data, int axis) => axis == 0 ? data[0] | (data[1] & 0x0F) << 8 : data[1] >> 4 | data[2] << 4;
        private sealed class Calibration(int center, int below, int above)
        {
            internal static Calibration Default => new(2048, 1434, 1434);

            private int belowExtent = Math.Max(1, (int)(below * 0.7f));
            private int aboveExtent = Math.Max(1, (int)(above * 0.7f));
            internal float Normalize(int value)
            {
                int raw = value - center;
                // SDL 从校准范围的 70% 开始，随实际移动扩展，补偿圆形摇杆的对角范围。
                if (raw < 0)
                {
                    this.belowExtent = Math.Max(this.belowExtent, -raw);
                    return raw / (float)this.belowExtent;
                }

                this.aboveExtent = Math.Max(this.aboveExtent, raw);
                return raw / (float)this.aboveExtent;
            }
        }

        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            bool enabled = lowFrequency != 0 || highFrequency != 0;
            if (!enabled && !this.rumbleTouched && !this.rumblePending)
            {
                return true;
            }

            long now = this.getTicks();
            if (this.rumblePending && !SendPendingRumble(now))
            {
                return false;
            }

            if (now - this.lastRumbleWrite < RumbleWriteInterval)
            {
                if (enabled)
                {
                    // 对齐 SDL：同一发送间隔保留最大强度，后来的非零请求取消待发停止。
                    this.pendingRumble = Math.Max(this.pendingRumble, ((uint)lowFrequency << 16) | highFrequency);
                    this.rumblePending = true;
                    this.rumbleZeroPending = false;
                }
                else
                {
                    this.rumbleZeroPending = true;
                }

                return true;
            }

            this.rumbleZeroPending = false;
            return WriteRumble(lowFrequency, highFrequency);
        }

        private bool SendPendingRumble(long now)
        {
            if (now - this.lastRumbleWrite < RumbleWriteInterval)
            {
                return true;
            }

            if (this.rumblePending)
            {
                uint intensity = this.pendingRumble;
                this.rumblePending = false;
                this.pendingRumble = 0;
                return WriteRumble((ushort)(intensity >> 16), (ushort)intensity);
            }

            if (this.rumbleZeroPending)
            {
                this.rumbleZeroPending = false;
                return WriteRumble(0, 0);
            }

            return true;
        }

        private bool WriteRumble(ushort lowFrequency, ushort highFrequency)
        {
            bool enabled = lowFrequency != 0 || highFrequency != 0;
            this.rumbleTouched = true;
            SdlSwitchRumble.Encode(this.rumbleData.AsSpan(0, 4), lowFrequency, highFrequency);
            this.rumbleData.AsSpan(0, 4).CopyTo(this.rumbleData.AsSpan(4, 4));
            Span<byte> packet = stackalloc byte[64];
            packet.Clear();
            packet[0] = 0x10;
            packet[1] = (byte)(this.sequence++ & 15);
            this.rumbleData.CopyTo(packet[2..]);
            bool result = this.transport.WriteOutput(packet[..(IsBluetooth ? 49 : 64)], SdlHidOutputMerge.Never);
            // SDL 从排队时开始计算 30/50 ms 节流；不能把入队成功记作物理写入成功。
            this.lastRumbleWrite = this.getTicks();
            if (result && !enabled)
            {
                this.rumbleTouched = false;
            }

            return result;
        }

        public void Dispose()
        {
            try
            {
                this.transport.FlushOutput();
                this.rumblePending = false;
                this.rumbleZeroPending = false;
                this.pendingRumble = 0;
                if (this.rumbleTouched)
                {
                    // 关闭后没有下一轮输入更新，必须在句柄释放前实际发送停止。
                    long delay = RumbleWriteInterval - (this.getTicks() - this.lastRumbleWrite);
                    if (delay > 0)
                    {
                        System.Threading.Thread.Sleep((int)delay);
                    }

                    _ = WriteRumble(0, 0);
                }

                this.transport.FlushOutput();
                if (this.initialized && !this.simpleMode && this.initialInputMode is 0 or 0x3F)
                {
                    _ = Subcommand(0x03, [0x3F]);
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                this.transport.Dispose();
            }
        }
    }
}
