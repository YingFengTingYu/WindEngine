using OpenOrbis;
using WindEngine.Input;
using NativeKeys = OpenOrbis.ShadPS4.Keyboard;
using NativeMouse = OpenOrbis.ShadPS4.Mouse;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>Optional keyboard and merged mouse for the first logged-in user.</summary>
internal sealed unsafe class PS4Hid : IDisposable
{
    private readonly int width, height;
    private readonly bool readMouse, readKeys;
    private readonly Queue<InputMouseState> mouseSamples = new(64);
    private int user = -1, keyboard = -1, mouse = -1;
    private InputPoint position;
    private bool drainMouse;
    private uint suppressedButtons, lastButtons;
    internal PS4Keyboard Keyboard { get; }
    internal InputMouseState Mouse { get; private set; } = new(new(-1, -1), default, default, 0);

    internal PS4Hid(PS4HostOptions options)
    {
        width = options.OutputWidth;
        height = options.OutputHeight;
        position = new(width / 2, height / 2);
        readMouse = options.EnableMouse;
        readKeys = options.EnableKeyboard;
        if (readKeys) Check(OpenOrbis.Keyboard.sceKeyboardInit(), nameof(OpenOrbis.Keyboard.sceKeyboardInit));
        if (readKeys || options.EnableSoftwareKeyboard) Keyboard = new(options.EnableSoftwareKeyboard, readKeys);
        if (readMouse) Check(NativeMouse.sceMouseInit(), nameof(NativeMouse.sceMouseInit));
    }

    private static void Check(int status, string function)
    {
        if (status < 0) throw new IOException($"{function} returned 0x{status:x8}.");
    }

    private void Attach(int id)
    {
        if (user != -1) Close();
        if (id < 0) return;
        try
        {
            if (readKeys)
            {
                keyboard = OpenOrbis.Keyboard.sceKeyboardOpen(id, 0, 0, null);
                Check(keyboard, nameof(OpenOrbis.Keyboard.sceKeyboardOpen));
            }
            if (readMouse)
            {
                NativeMouse.OrbisMouseOpenParam merged = new() { flag = 1 };
                mouse = NativeMouse.sceMouseOpen(id, 0, 0, &merged);
                Check(mouse, nameof(NativeMouse.sceMouseOpen));
            }
            user = id;
            if (Keyboard != null) Keyboard.UserId = id;
        }
        catch (Exception failure) { throw DisposalBatch.Preserve(failure, Close); }
    }

    internal void Update(int firstUser)
    {
        if (firstUser != user) Attach(firstUser);
        if (Keyboard?.Editing == true) return;
        if (keyboard >= 0)
        {
            Check(NativeKeys.ReadState(keyboard, out var data), nameof(NativeKeys.sceKeyboardReadState));
            Keyboard.Update(new ReadOnlySpan<ushort>(data.keycodes, checked((int)data.nkeys)),
                data.mods, Environment.TickCount64);
        }
        if (mouse >= 0)
        {
            // Match the shadPS4 queue capacity. Drain events that accumulated in the background.
            const int capacity = 64;
            var data = stackalloc NativeMouse.OrbisMouseData[capacity];
            int count = NativeMouse.sceMouseRead(mouse, data, capacity);
            Check(count, nameof(NativeMouse.sceMouseRead));
            if (count > capacity) throw new InvalidDataException("Invalid mouse report count.");
            for (int i = 0; i < count; ++i) Apply(data[i]);
            drainMouse = false;
        }
    }

    internal void Apply(in NativeMouse.OrbisMouseData sample)
    {
        lastButtons = sample.connected != 0 ? sample.buttons : 0;
        if (drainMouse)
        {
            suppressedButtons = lastButtons;
            return;
        }
        if (sample.connected == 0)
        {
            suppressedButtons = 0;
            if (Mouse.Position.X < 0) return;
            Mouse = Mouse.Canceled();
        }
        else
        {
            position = new(Math.Clamp(position.X + sample.x_axis, 0, width - 1),
                           Math.Clamp(position.Y + sample.y_axis, 0, height - 1));
            suppressedButtons &= sample.buttons;
            uint buttons = sample.buttons & ~suppressedButtons;
            var state = Mouse with { Position = position };
            for (int i = 0; i < 5; i++)
                state = state.WithButton((MouseButton)i, (buttons & (1 << i)) != 0);
            Mouse = state.Scroll(unchecked(sample.wheel * InputMouseState.WheelDeltaPerStep),
                                 unchecked(sample.tilt * InputMouseState.WheelDeltaPerStep));
        }
        if (mouseSamples.Count == 64) mouseSamples.Dequeue();
        mouseSamples.Enqueue(Mouse);
    }

    internal bool TryDequeue(out InputMouseState state) => mouseSamples.TryDequeue(out state);

    internal void Suspend()
    {
        Keyboard?.Suspend();
        mouseSamples.Clear();
        suppressedButtons = lastButtons;
        Mouse = Mouse.Canceled();
        drainMouse = true;
    }

    internal void Discard()
    {
        Keyboard?.Discard();
        mouseSamples.Clear();
    }

    private void Close()
    {
        int previousKeyboard = keyboard, previousMouse = mouse;
        user = keyboard = mouse = -1;
        if (Keyboard != null) Keyboard.UserId = -1;
        Suspend();
        int keys = previousKeyboard >= 0 ? OpenOrbis.Keyboard.sceKeyboardClose(previousKeyboard) : 0;
        int pointer = previousMouse >= 0 ? NativeMouse.sceMouseClose(previousMouse) : 0;
        Keyboard?.CancelDialog();
        Check(keys, nameof(OpenOrbis.Keyboard.sceKeyboardClose));
        Check(pointer, nameof(NativeMouse.sceMouseClose));
    }

    public void Dispose()
    {
        Close();
        Keyboard?.StopTextInput();
    }
}
