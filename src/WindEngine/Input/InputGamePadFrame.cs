namespace WindEngine.Input
{
    /// <summary>Four physical controllers sampled together. A disconnected slot contains the default state.</summary>
#if !ILBACKPORT
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
#else
    [System.Runtime.CompilerServices.InlineArray(Capacity)]
#endif
    public struct InputGamePadFrame
    {
        public const int Capacity = 4;
#if !ILBACKPORT
        private InputGamePadState first, second, third, fourth;
        public InputGamePadState this[int index]
        {
            readonly get => index switch
            {
                0 => first, 1 => second, 2 => third, 3 => fourth, _ => throw new IndexOutOfRangeException()
            };
            set
            {
                switch (index)
                {
                    case 0: first = value; break;
                    case 1: second = value; break;
                    case 2: third = value; break;
                    case 3: fourth = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }
#else
        private InputGamePadState first;

        // C# lowers accesses on the inline array directly. Clients compiled against the
        // modern package still need get_Item and set_Item after ILBackport expands it.
#pragma warning disable CS9181
        public InputGamePadState this[int index]
        {
            readonly get => this[index];
            set => this[index] = value;
        }
#pragma warning restore CS9181
#endif

        public InputGamePadFrame(InputGamePadState primary)
        {
            this = default;
            this[0] = primary;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal void SetSlot(int index, InputGamePadState state) => this[index] = state;

        internal readonly int Find(int deviceId)
        {
            for (int i = 0; i < Capacity; i++)
                if (this[i].IsConnected && this[i].DeviceId == deviceId) return i;
            return -1;
        }

        internal static InputGamePadFrame AssignSlots(in InputGamePadFrame previous, in InputGamePadFrame incoming)
        {
            InputGamePadFrame result = default;
            for (int i = 0; i < Capacity; i++)
            {
                if (!incoming[i].IsConnected) continue;
                int slot = previous.Find(incoming[i].DeviceId);
                if (slot >= 0 && !result[slot].IsConnected) result[slot] = incoming[i].Normalized();
            }
            int free = 0;
            for (int i = 0; i < Capacity; i++)
            {
                if (!incoming[i].IsConnected || result.Find(incoming[i].DeviceId) >= 0) continue;
                while (result[free].IsConnected) free++;
                result[free] = incoming[i].Normalized();
            }
            return result;
        }
    }

    // 顺序与游戏的六套手柄素材一致；未归类的设备使用 Xbox。
    public enum InputGamePadType
    {
        Xbox,
        Steam,
        PlayStation,
        Switch,
        JoyConLeft,
        JoyConRight
    }

    public readonly record struct InputGamePadState
    {
        public InputGamePadState(int deviceId, InputGamePadButtons buttons, InputPoint leftStick, float leftTrigger = 0f, float rightTrigger = 0f, InputPoint rightStick = default)
        {
            IsConnected = true;
            DeviceId = deviceId;
            Buttons = buttons;
            LeftStick = leftStick;
            LeftTrigger = leftTrigger;
            RightTrigger = rightTrigger;
            RightStick = rightStick;
        }

        internal InputGamePadState Normalized() => this with
        {
            LeftStick = LeftStick.Clamped(),
            RightStick = RightStick.Clamped(),
            LeftTrigger = float.IsFinite(LeftTrigger) ? Math.Clamp(LeftTrigger, 0, 1) : 0,
            RightTrigger = float.IsFinite(RightTrigger) ? Math.Clamp(RightTrigger, 0, 1) : 0
        };

        public bool IsConnected { get; init; }
        public int DeviceId { get; init; }
        public bool IsKeyboard { get; init; }
        public InputGamePadType Type { get; init; }
        public InputGamePadType DisplayType => IsConnected && Type is >= InputGamePadType.Xbox and <= InputGamePadType.JoyConRight ? Type : InputGamePadType.Xbox;
        public InputGamePadButtons Buttons { get; init; }
        // 摇杆范围 [-1, 1]，X 向右、Y 向上；扳机范围 [0, 1]。
        public InputPoint LeftStick { get; init; }
        public InputPoint RightStick { get; init; }
        public float LeftTrigger { get; init; }
        public float RightTrigger { get; init; }
    }

    [Flags]
    public enum InputGamePadButtons
    {
        None = 0,
        DPadUp = 0x0001,
        DPadDown = 0x0002,
        DPadLeft = 0x0004,
        DPadRight = 0x0008,
        Start = 0x0010,
        Back = 0x0020,
        LeftStick = 0x0040,
        RightStick = 0x0080,
        LeftShoulder = 0x0100,
        RightShoulder = 0x0200,
        A = 0x1000,
        B = 0x2000,
        X = 0x4000,
        Y = 0x8000
    }
}
