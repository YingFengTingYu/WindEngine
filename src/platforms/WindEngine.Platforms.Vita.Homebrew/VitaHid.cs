using System.Text;
using WindEngine.Input;

namespace WindEngine.Platforms.Vita.Homebrew;

// Optional USB/Bluetooth HID. Poll the first keyboard and mouse, without
// making an application depend on the presence of either device.
internal unsafe sealed class VitaHid
{
    private readonly HashSet<KeyCode> keys = new();
    private readonly Queue<InputMouseState> samples = new();
    private readonly StringBuilder text = new();
    private int keyboard = -1, mouse = -1;
    private long nextProbe;
    private ulong timestamp;
    private bool caps;
    private ulong flags;
    private byte held;
    private long repeatAt;
    private KeyCode? pendingEdit;
    private InputPoint position = new(480, 272);
    internal bool MouseAvailable => mouse >= 0;
    internal bool KeyboardUsed { get; private set; }
    internal InputKeyboardState Keyboard { get; private set; } = InputKeyboardState.Empty;
    internal InputMouseState Mouse { get; private set; } = new(new(-1, -1), default, default, 0);

    internal void Update(bool active)
    {
        if (!active)
        {
            ResetKeyboard();
            ResetMouse();
            Discard();
            nextProbe = 0;
            return;
        }
        long now = Environment.TickCount64;
        if (now >= nextProbe)
        {
            nextProbe = now + 1000;
            int handle = -1;
            int k = sceHidKeyboardEnumerate(&handle, 1) > 0 ? handle : -1;
            handle = -1;
            int m = sceHidMouseEnumerate(&handle, 1) > 0 ? handle : -1;
            if (keyboard != k) ResetKeyboard();
            if (mouse != m) ResetMouse();
            keyboard = k;
            mouse = m;
        }
        if (keyboard >= 0)
        {
            ReadKeyboard(now);
            // A held key produces no new HID timestamp.
            Repeat(now);
        }
        if (mouse >= 0) ReadMouse();
    }

    private void ResetKeyboard()
    {
        keyboard = -1;
        timestamp = 0;
        KeyboardUsed = caps = false;
        held = 0;
        pendingEdit = null;
        Keyboard = InputKeyboardState.Empty;
        text.Clear();
    }

    private void ResetMouse()
    {
        mouse = -1;
        Mouse = new(new(-1, -1), default, default, Mouse.ScrollWheelValue)
            { HorizontalScrollWheelValue = Mouse.HorizontalScrollWheelValue };
        samples.Clear();
    }

    private void ReadKeyboard(long now)
    {
        SceHidKeyboardReport report = default;
        SceHidKeyboardReport* ptr = &report;
        int n = sceHidKeyboardPeek((uint)keyboard, &ptr, 1);
        if (n < 0) { ResetKeyboard(); return; }
        if (n == 0 || ptr == null || ptr->timestamp == timestamp) return;
        timestamp = ptr->timestamp;
        ApplyKeys(ptr->modifiers[0], ptr->keycodes, now);
    }

    internal void ApplyKeys(byte mods, ReadOnlySpan<byte> scans, long now)
    {
        keys.Clear();
        if (!scans.Contains(held)) held = 0;
        flags = (uint)((mods | (mods >> 4)) & 15) | (1UL << 10);
        for (int i = 0; i < 8; i++)
            if ((mods & (1 << i)) != 0) keys.Add(VitaHidKeys.MapKey(224 + i));
        foreach (byte scan in scans)
        {
            var key = VitaHidKeys.MapKey(scan, flags);
            if (key == KeyCode.Unknown || !keys.Add(key) || !Keyboard.IsKeyUp(key)) continue;
            KeyboardUsed = true;
            if (key == KeyCode.Capital) caps = !caps;
            char c = VitaHidKeys.TranslateCharacter(scan, flags | (caps ? 256UL : 0UL));
            if (c != '\0') text.Append(c);
            if (c != '\0' || Editing(key))
            {
                held = scan;
                repeatAt = now + 500;
            }
        }
        if (!keys.SetEquals(Keyboard.PressedKeys))
            Keyboard = keys.Count == 0 ? InputKeyboardState.Empty : new InputKeyboardState(keys);
    }

    private static bool Editing(KeyCode key) => key is KeyCode.Back or KeyCode.Delete or
        KeyCode.Left or KeyCode.Right or KeyCode.Up or KeyCode.Down or KeyCode.Home or KeyCode.End;

    internal void Repeat(long now)
    {
        if (held == 0 || now < repeatAt) return;
        // Re-evaluate modifiers without replaying an entire backlog after a pause.
        repeatAt = now + 50;
        char c = VitaHidKeys.TranslateCharacter(held, flags | (caps ? 256UL : 0UL));
        if (c != '\0') text.Append(c);
        else
        {
            var key = VitaHidKeys.MapKey(held, flags);
            if (Editing(key)) pendingEdit = key;
        }
    }

    private void ReadMouse()
    {
        const int count = 16;
        var data = stackalloc SceHidMouseReport[count];
        var reports = stackalloc SceHidMouseReport*[count];
        for (int i = 0; i < count; i++) reports[i] = data + i;
        int n = sceHidMouseRead((uint)mouse, reports, count);
        if (n < 0) { ResetMouse(); return; }
        for (int i = 0; i < Math.Min(n, count); i++)
        {
            var r = reports[i];
            if (r == null) continue;
            position = new(Math.Clamp(position.X + r->rel_x, 0, 959), Math.Clamp(position.Y + r->rel_y, 0, 543));
            var state = Mouse with { Position = position };
            for (int j = 0; j < 5; j++) state = state.WithButton((MouseButton)j, (r->buttons & (1 << j)) != 0);
            Mouse = state.Scroll(r->wheel * InputMouseState.WheelDeltaPerStep, r->tilt * InputMouseState.WheelDeltaPerStep);
            if (samples.Count >= 64) samples.Dequeue();
            samples.Enqueue(Mouse);
        }
    }

    internal bool TryDequeue(out InputMouseState sample) => samples.TryDequeue(out sample);
    internal void Discard()
    {
        samples.Clear();
        text.Clear();
        held = 0;
        pendingEdit = null;
    }

    internal void Pump(VitaTextInput input, Action<KeyCode> repeat)
    {
        if (pendingEdit is { } edit)
        {
            pendingEdit = null;
            repeat(edit);
        }
        if (text.Length == 0) return;
        var value = text.ToString();
        text.Clear();
        input.Receive(value);
    }
}
