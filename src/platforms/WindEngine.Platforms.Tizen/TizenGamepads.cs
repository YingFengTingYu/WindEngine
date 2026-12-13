using System.Diagnostics;
using System.Runtime.CompilerServices;
using Tizen.TV.Accessory;
using WindEngine.Input;

namespace WindEngine.Platforms.Tizen;

/// <summary>Shares only immutable samples with the GL thread; TV API calls stay on NUI.</summary>
internal sealed class TizenGamepads(SynchronizationContext ui) : IDisposable
{
    private sealed record Snapshot(InputGamePadFrame Frame, GamepadCapabilities[] Capabilities);
    private Snapshot snapshot = new(default, new GamepadCapabilities[InputGamePadFrame.Capacity]);
    private readonly int[] ids = new int[InputGamePadFrame.Capacity];
    private readonly long[] motorDeadlines = new long[InputGamePadFrame.Capacity];
    private global::Tizen.NUI.Timer timer;
    private int slots, nextId = 1_000_000;
    private volatile bool unavailable;
    private volatile bool suspended;
    public bool UsesPolling => !unavailable && slots > 0;

    public void Start()
    {
        try
        {
            slots = GetSlotCount();
            if (slots == 0) return;
            timer = new(16);
            timer.Tick += (_, _) => { if (!suspended) Poll(); return !unavailable; };
            Poll();
            if (!unavailable) timer.Start();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Disable(e); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetSlotCount() => Math.Clamp(GamePad.MaximumGamePadCount, 0, InputGamePadFrame.Capacity);

    private void Poll()
    {
        try
        {
            var last = Volatile.Read(ref snapshot);
            InputGamePadFrame frame = default;
            GamepadCapabilities[] caps = last.Capabilities;
            for (int i = 0; i < slots; i++)
            {
                var state = Read(i, out GamepadCapabilities detected, ids[i] == 0);
                if (state.IsConnected && ids[i] == 0)
                {
                    ids[i] = ++nextId;
                    if (ReferenceEquals(caps, last.Capabilities)) caps = (GamepadCapabilities[])caps.Clone();
                    caps[i] = detected;
                }
                else if (!state.IsConnected && ids[i] != 0)
                {
                    ids[i] = 0;
                    motorDeadlines[i] = 0;
                    if (ReferenceEquals(caps, last.Capabilities)) caps = (GamepadCapabilities[])caps.Clone();
                    caps[i] = default;
                }

                if (state.IsConnected) frame[i] = state with { DeviceId = ids[i] };
                if (motorDeadlines[i] != 0 && Stopwatch.GetTimestamp() >= motorDeadlines[i])
                {
                    motorDeadlines[i] = 0;
                    SetMotors(i, 0, 0);
                }
            }
            bool changed = !ReferenceEquals(caps, last.Capabilities);
            for (int i = 0; i < slots && !changed; i++) changed = frame[i] != last.Frame[i];
            if (changed) Volatile.Write(ref snapshot, new(frame, caps));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Disable(e); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static InputGamePadState Read(int slot, out GamepadCapabilities capabilities, bool queryCapabilities)
    {
        capabilities = default;
        PlayerIndex player = Slot(slot);
        GamePadState state = GamePad.GetState(player, GamePadDeadZone.None);
        if (!state.IsConnected) return default;
        if (queryCapabilities)
        {
            var c = GamePad.GetCapabilities(player);
            capabilities = new(true, null,
                c.HasLeftVibrationMotor && c.HasRightVibrationMotor ? GamepadRumble.DualMotor :
                c.HasLeftVibrationMotor || c.HasRightVibrationMotor ? GamepadRumble.SingleChannel : GamepadRumble.None,
                Flag(c.HasAButton, InputGamePadButtons.A) | Flag(c.HasBButton, InputGamePadButtons.B) |
                Flag(c.HasXButton, InputGamePadButtons.X) | Flag(c.HasYButton, InputGamePadButtons.Y) |
                Flag(c.HasStartButton, InputGamePadButtons.Start) | Flag(c.HasBackButton, InputGamePadButtons.Back) |
                Flag(c.HasDPadUpButton, InputGamePadButtons.DPadUp) | Flag(c.HasDPadDownButton, InputGamePadButtons.DPadDown) |
                Flag(c.HasDPadLeftButton, InputGamePadButtons.DPadLeft) | Flag(c.HasDPadRightButton, InputGamePadButtons.DPadRight) |
                Flag(c.HasLeftShoulderButton, InputGamePadButtons.LeftShoulder) | Flag(c.HasRightShoulderButton, InputGamePadButtons.RightShoulder) |
                Flag(c.HasLeftStickButton, InputGamePadButtons.LeftStick) | Flag(c.HasRightStickButton, InputGamePadButtons.RightStick),
                (c.HasLeftXThumbStick || c.HasLeftYThumbStick ? GamepadAxes.LeftStick : 0) |
                (c.HasRightXThumbStick || c.HasRightYThumbStick ? GamepadAxes.RightStick : 0) |
                (c.HasLeftTrigger ? GamepadAxes.LeftTrigger : 0) | (c.HasRightTrigger ? GamepadAxes.RightTrigger : 0));
        }
        var b = state.Buttons;
        var d = state.DPad;
        InputGamePadButtons buttons =
            Flag(b.A == ButtonState.Pressed, InputGamePadButtons.A) | Flag(b.B == ButtonState.Pressed, InputGamePadButtons.B) |
            Flag(b.X == ButtonState.Pressed, InputGamePadButtons.X) | Flag(b.Y == ButtonState.Pressed, InputGamePadButtons.Y) |
            Flag(b.Start == ButtonState.Pressed, InputGamePadButtons.Start) | Flag(b.Back == ButtonState.Pressed, InputGamePadButtons.Back) |
            Flag(b.LeftShoulder == ButtonState.Pressed, InputGamePadButtons.LeftShoulder) |
            Flag(b.RightShoulder == ButtonState.Pressed, InputGamePadButtons.RightShoulder) |
            Flag(b.LeftStick == ButtonState.Pressed, InputGamePadButtons.LeftStick) | Flag(b.RightStick == ButtonState.Pressed, InputGamePadButtons.RightStick) |
            Flag(d.Up == ButtonState.Pressed, InputGamePadButtons.DPadUp) | Flag(d.Down == ButtonState.Pressed, InputGamePadButtons.DPadDown) |
            Flag(d.Left == ButtonState.Pressed, InputGamePadButtons.DPadLeft) | Flag(d.Right == ButtonState.Pressed, InputGamePadButtons.DPadRight);
        var left = state.ThumbSticks.Left;
        var right = state.ThumbSticks.Right;
        return new InputGamePadState(0, buttons, new(left.X, left.Y), state.Triggers.Left, state.Triggers.Right, new(right.X, right.Y)).Normalized();
    }

    private static InputGamePadButtons Flag(bool set, InputGamePadButtons bit) => set ? bit : 0;
    private static PlayerIndex Slot(int i) => i switch { 0 => PlayerIndex.One, 1 => PlayerIndex.Two, 2 => PlayerIndex.Three, _ => PlayerIndex.Four };
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool SetMotors(int i, float left, float right) => GamePad.SetVibration(Slot(i), left, right);

    public InputGamePadFrame GetFrame() => suspended ? default : Volatile.Read(ref snapshot).Frame;
    public GamepadCapabilities Capabilities(InputGamePadState state)
    {
        var current = Volatile.Read(ref snapshot);
        int slot = current.Frame.Find(state.DeviceId);
        return slot < 0 ? new(state.IsConnected, null, GamepadRumble.None) : current.Capabilities[slot];
    }

    public bool Vibrate(int device, float left, float right, TimeSpan duration)
    {
        var current = Volatile.Read(ref snapshot);
        int slot = current.Frame.Find(device);
        if (suspended || unavailable || slot < 0 || current.Capabilities[slot].Rumble == GamepadRumble.None) return false;
        left = Clamp(left);
        right = Clamp(right);
        double seconds = Math.Clamp(duration.TotalSeconds, 0, 60);
        ui.Post(_ =>
        {
            if (suspended || unavailable || ids[slot] != device) return;
            try
            {
                if (SetMotors(slot, seconds == 0 ? 0 : left, seconds == 0 ? 0 : right))
                    motorDeadlines[slot] = seconds == 0 ? 0 : Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { global::Tizen.Log.Warn("WindEngine", e.Message); }
        }, null);
        return true;
    }

    private static float Clamp(float value) => float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    public void SetActive(bool active)
    {
        suspended = !active;
        if (!active) StopMotors();
    }

    private void StopMotors()
    {
        for (int i = 0; i < motorDeadlines.Length; i++)
        {
            if (motorDeadlines[i] == 0) continue;
            motorDeadlines[i] = 0;
            try { SetMotors(i, 0, 0); }
            catch (Exception e) when (e is not OutOfMemoryException) { global::Tizen.Log.Warn("WindEngine", e.Message); }
        }
    }

    private void Disable(Exception e)
    {
        StopMotors();
        unavailable = true;
        Volatile.Write(ref snapshot, new(default, new GamepadCapabilities[InputGamePadFrame.Capacity]));
        global::Tizen.Log.Warn("WindEngine", "TV GamePad API unavailable: " + e.Message);
    }

    public void Dispose()
    {
        suspended = true;
        StopMotors();
        timer?.Stop();
        timer?.Dispose();
    }
}
