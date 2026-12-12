using WindEngine.Platforms.Windows.Input.Sdl;
using WindEngine.Input;
namespace WindEngine.Platforms.Windows.Input
{
    using System;
    using System.Buffers.Binary;
    using WindEngine;

    // SDL Switch 2 的 USB 命令及基础输入。Bulk 回复和 HID/Interrupt 状态不是同一个读取通道。
    internal sealed class Switch2HidGamepad(IWindowsHidTransport transport, IWindowsUsbCommands commands, ushort product, Func<long> getTicks = null) : WindowsHidGamepad(transport), IWindowsJoyCon, IWindowsHidRumble
    {
        private readonly int[] centers = [2048, 2048, 2048, 2048];
        private readonly int[] below = [2048, 2048, 2048, 2048];
        private readonly int[] above = [2048, 2048, 2048, 2048];
        private byte leftZero, rightZero;
        private readonly Func<long> ticks = getTicks ?? (() => Environment.TickCount64);
        private ushort lowRumble, highRumble;
        private uint rumbleError;
        private byte rumbleSequence;
        private long nextRumble;
        private bool rumbleUpdated, rumbleTouched;
        internal bool IsPaired { get; set; }
        public bool SupportsRumble => this.Transport.CanWrite;
        public int RumbleRefreshMilliseconds => 0; // 协议每 12 ms 自行刷新；组合 Joy-Con 使用 24 ms。
        public SwitchControllerKind Kind => product == 0x2067 ? SwitchControllerKind.JoyConLeft : product == 0x2066 ? SwitchControllerKind.JoyConRight : SwitchControllerKind.Pro;
        public bool SlPressed { get; private set; }
        public bool SrPressed { get; private set; }
        internal override string Name => "Switch 2 USB";
        protected override bool ReportsOnlyChanges => true;

        protected override bool PrepareDevice()
        {
            byte[] left = ReadFlash(0x13080), right = ReadFlash(0x130C0);
            if (left != null)
            {
                ApplyCalibration(left.AsSpan(0x28, 9), 0);
            }

            if (right != null)
            {
                ApplyCalibration(right.AsSpan(0x28, 9), 1);
            }

            left = ReadFlash(0x1FC040);
            right = ReadFlash(0x1FC080);
            if (left != null && left[0] == 0xB2 && left[1] == 0xA1)
            {
                ApplyCalibration(left.AsSpan(2, 9), 0);
            }

            if (right != null && right[0] == 0xB2 && right[1] == 0xA1)
            {
                ApplyCalibration(right.AsSpan(2, 9), 1);
            }

            if (product == 0x2073)
            {
                byte[] trigger = ReadFlash(0x13140);
                if (trigger != null)
                {
                    this.leftZero = trigger[0];
                    this.rightZero = trigger[1];
                }
            }

            ReadOnlyMemory<byte>[] setup = [new byte[]
            {
                7,
                0x91,
                0,
                1,
                0,
                0,
                0,
                0
            }, new byte[]
            {
                0x0C,
                0x91,
                0,
                2,
                0,
                4,
                0,
                0,
                0x27,
                0,
                0,
                0
            }, new byte[]
            {
                0x11,
                0x91,
                0,
                1,
                0,
                0,
                0,
                0
            }, new byte[]
            {
                0x0A,
                0x91,
                0,
                8,
                0,
                20,
                0,
                0,
                1,
                255,
                255,
                255,
                255,
                255,
                255,
                255,
                255,
                0x35,
                0,
                0x46,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0
            }, new byte[]
            {
                0x0C,
                0x91,
                0,
                4,
                0,
                4,
                0,
                0,
                0x27,
                0,
                0,
                0
            }, new byte[]
            {
                1,
                0x91,
                0,
                0x0C,
                0,
                0,
                0,
                0
            }, new byte[]
            {
                1,
                0x91,
                0,
                1,
                0,
                0,
                0,
                0
            }, new byte[]
            {
                8,
                0x91,
                0,
                2,
                0,
                4,
                0,
                0,
                1,
                0,
                0,
                0
            }, new byte[]
            {
                3,
                0x91,
                0,
                0x0A,
                0,
                4,
                0,
                0,
                5,
                0,
                0,
                0
            }, new byte[]
            {
                3,
                0x91,
                0,
                0x0D,
                0,
                8,
                0,
                0,
                1,
                0,
                255,
                255,
                255,
                255,
                255,
                255
            }

            ];
            Span<byte> reply = stackalloc byte[64];
            foreach (ReadOnlyMemory<byte> command in setup)
            {
                if (!commands.WriteCommand(command.Span))
                {
                    return false;
                }

                _ = commands.ReadReply(reply, 100); // SDL 不因初始化命令没有回复而拒绝设备。
            }

            return true;
        }

        public bool SetRumble(ushort lowFrequency, ushort highFrequency)
        {
            if (!SupportsRumble)
            {
                return false;
            }

            if (this.lowRumble != lowFrequency || this.highRumble != highFrequency)
            {
                this.lowRumble = lowFrequency;
                this.highRumble = highFrequency;
                this.rumbleUpdated = true;
            }

            return true;
        }

        protected override bool UpdateTransport()
        {
            _ = UpdateRumble(); // SDL 记录输出失败，但仍继续读取输入。
            return true;
        }

        private bool UpdateRumble()
        {
            if ((!this.rumbleUpdated && this.lowRumble == 0 && this.highRumble == 0) || this.ticks() < this.nextRumble)
            {
                return true;
            }

            Span<byte> report = stackalloc byte[64];
            report.Clear();
            report[1] = (byte)(0x50 | (this.rumbleSequence++ & 15));
            if (product == 0x2073)
            {
                report[0] = 3;
                uint strength = Math.Max(this.lowRumble, this.highRumble);
                if (strength == 0)
                {
                    report[2] = 2;
                    this.rumbleError = 0;
                }
                else if (this.rumbleError < strength)
                {
                    report[2] = 1;
                    this.rumbleError += ushort.MaxValue - strength;
                }
                else
                {
                    this.rumbleError -= strength;
                }
            }
            else
            {
                report[0] = product == 0x2069 ? (byte)2 : (byte)1;
                int high = this.highRumble * 29000 / ushort.MaxValue, low = this.lowRumble * 29000 / ushort.MaxValue;
                report[2] = 0x87;
                report[3] = (byte)(((high >> 4) & 0xFC) | 1);
                report[4] = (byte)((high >> 12) | 0x20);
                report[5] = (byte)((low & 0xC0) | 0x11);
                report[6] = (byte)(low >> 8);
                if (product == 0x2069)
                {
                    report.Slice(1, 6).CopyTo(report[17..]);
                }
            }

            this.rumbleUpdated = false;
            bool active = this.lowRumble != 0 || this.highRumble != 0;
            this.nextRumble = active ? (this.nextRumble == 0 ? this.ticks() : this.nextRumble) + (IsPaired ? 24 : 12) : 0;
            this.rumbleTouched |= active;
            bool result = this.Transport.WriteOutput(report, SdlHidOutputMerge.Never);
            if (result && !active)
            {
                this.rumbleTouched = false;
            }

            return result;
        }

        public override void Dispose()
        {
            try
            {
                this.Transport.FlushOutput();
                if (this.rumbleTouched)
                {
                    this.lowRumble = this.highRumble = 0;
                    this.rumbleUpdated = true;
                    long delay = this.nextRumble - this.ticks();
                    if (delay > 0)
                    {
                        System.Threading.Thread.Sleep((int)Math.Min(delay, 24));
                    }

                    this.nextRumble = 0;
                    _ = UpdateRumble();
                }
            }
            finally
            {
                base.Dispose();
            }
        }

        private byte[] ReadFlash(uint address)
        {
            Span<byte> command = stackalloc byte[16];
            command.Clear();
            command[0] = 2;
            command[1] = 0x91;
            command[3] = 1;
            command[5] = 8;
            BinaryPrimitives.WriteUInt32LittleEndian(command[12..], address);
            if (!commands.WriteCommand(command))
            {
                return null;
            }

            byte[] response = new byte[80];
            if (commands.ReadReply(response, 100) != response.Length)
            {
                return null;
            }

            return response.AsSpan(16, 64).ToArray();
        }

        internal void ApplyCalibration(ReadOnlySpan<byte> data, int stick)
        {
            if (data.Length < 9 || (uint)stick > 1)
            {
                return;
            }

            for (int axis = 0; axis < 2; axis++)
            {
                int c = Unpack(data, axis), max = Unpack(data[3..], axis), min = Unpack(data[6..], axis);
                if (c is > 0 and < 4095 && max is > 0 and < 4095 && min is > 0 and < 4095)
                {
                    this.centers[stick * 2 + axis] = c;
                    this.above[stick * 2 + axis] = max;
                    this.below[stick * 2 + axis] = min;
                }
            }
        }

        internal override bool TryDecode(ReadOnlySpan<byte> d, int id, out InputGamePadState state)
        {
            state = default;
            if (d.Length < 64)
            {
                return false;
            }

            byte face = d[5], meta = d[6], left = d[7];
            InputGamePadButtons b = 0;
            if ((face & 1) != 0)
            {
                b |= InputGamePadButtons.X;
            }

            if ((face & 2) != 0)
            {
                b |= InputGamePadButtons.Y;
            }

            if ((face & 4) != 0)
            {
                b |= InputGamePadButtons.A;
            }

            if ((face & 8) != 0)
            {
                b |= InputGamePadButtons.B;
            }

            if ((face & (product == 0x2073 ? 128 : 64)) != 0)
            {
                b |= InputGamePadButtons.RightShoulder;
            }

            if ((meta & 8) != 0) b |= InputGamePadButtons.LeftStick;
            if ((meta & 4) != 0) b |= InputGamePadButtons.RightStick;
            if ((meta & 1) != 0 && product != 0x2073)
            {
                b |= InputGamePadButtons.Back;
            }

            if ((meta & 2) != 0)
            {
                b |= InputGamePadButtons.Start;
            }

            if ((left & 1) != 0)
            {
                b |= InputGamePadButtons.DPadDown;
            }

            if ((left & 2) != 0)
            {
                b |= InputGamePadButtons.DPadUp;
            }

            if ((left & 4) != 0)
            {
                b |= InputGamePadButtons.DPadRight;
            }

            if ((left & 8) != 0)
            {
                b |= InputGamePadButtons.DPadLeft;
            }

            if ((left & (product == 0x2073 ? 128 : 64)) != 0)
            {
                b |= InputGamePadButtons.LeftShoulder;
            }

            byte rail = Kind == SwitchControllerKind.JoyConLeft ? left : face;
            SlPressed = (rail & 0x20) != 0;
            SrPressed = (rail & 0x10) != 0;
            float lt = product == 0x2073 ? Math.Clamp((d[61] - this.leftZero) / (float)Math.Max(1, 232 - this.leftZero), 0, 1) : (left & 128) != 0 ? 1 : 0;
            float rt = product == 0x2073 ? Math.Clamp((d[62] - this.rightZero) / (float)Math.Max(1, 232 - this.rightZero), 0, 1) : (face & 128) != 0 ? 1 : 0;
            state = new(id, b, new(Axis(Unpack(d[11..], 0), 0), Axis(Unpack(d[11..], 1), 1)), lt, rt, new(Axis(Unpack(d[14..], 0), 2), Axis(Unpack(d[14..], 1), 3)));
            return true;
        }

        private float Axis(int value, int axis) => Math.Clamp((value - this.centers[axis]) / (float)(value < this.centers[axis] ? this.below[axis] : this.above[axis]), -1, 1);
        private static int Unpack(ReadOnlySpan<byte> data, int axis) => axis == 0 ? data[0] | ((data[1] & 15) << 8) : (data[1] >> 4) | (data[2] << 4);
    }
}
