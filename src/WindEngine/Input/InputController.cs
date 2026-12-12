using WindEngine.App.Storage;

namespace WindEngine.Input;

/// <summary>Owns player assignments, the active UI controller and per-device output for one application.</summary>
public sealed class InputController
{
    private readonly IInputSource source;
    private readonly IRegistry registry;
    private readonly TimeProvider clock;
    private readonly int threadId = Environment.CurrentManagedThreadId;
    private readonly Effect?[] effects = new Effect?[InputGamePadFrame.Capacity];
    private readonly record struct Effect(int Device, long Start, TimeSpan Duration, bool FollowActive);

    internal InputController(IInputSource source, IRegistry registry, TimeProvider clock)
    {
        this.source = source;
        this.registry = registry;
        this.clock = clock;
    }

    internal InputGamePadFrame Players { get; private set; }
    public int? ActivePlayer { get; private set; }
    public InputGamePadState ActiveGamepad => ActivePlayer is int slot ? Players[slot] : default;
    public InputGamePadType GamepadType => ActiveGamepad.DisplayType;
    public bool SupportsGamepadVibration => ActivePlayer is int slot &&
        GetCapabilities(slot).Rumble != GamepadRumble.None && !ActiveGamepad.IsKeyboard;

    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != threadId)
            throw new InvalidOperationException("Use the owning application's input thread.");
    }

    internal GamepadCapabilities GetCapabilities(int slot)
    {
        VerifyAccess();
        var pad = Players[slot];
        return pad.IsConnected ? source.GetGamepadCapabilities(pad) : default;
    }

    internal void Publish(in InputGamePadFrame incoming, int? selectedId)
    {
        var previous = ActiveGamepad;
        Players = InputGamePadFrame.AssignSlots(Players, incoming);
        int slot = selectedId.HasValue ? Players.Find(selectedId.Value) : -1;
        if (slot < 0 && previous.IsConnected) slot = Players.Find(previous.DeviceId);
        if (slot < 0)
        {
            slot = 0;
            while (slot < InputGamePadFrame.Capacity && !Players[slot].IsConnected) slot++;
        }
        ActivePlayer = slot < InputGamePadFrame.Capacity ? slot : null;
        bool enabled = registry.GetBool("input.vibration") != false;
        long now = clock.GetTimestamp();
        for (int i = 0; i < effects.Length; i++)
        {
            if (effects[i] is not Effect effect) continue;
            var pad = Players[i];
            if (!enabled || !pad.IsConnected || pad.IsKeyboard || pad.DeviceId != effect.Device ||
                effect.FollowActive && i != ActivePlayer || clock.GetElapsedTime(effect.Start, now) >= effect.Duration)
                Stop(i);
        }
    }

    /// <summary>A shorter default pulse never cuts short a longer one. Player-specific effects replace either kind.</summary>
    public void VibrateGamepad(TimeSpan duration)
    {
        VerifyAccess();
        if (duration <= TimeSpan.Zero) { StopGamepadVibration(); return; }
        if (ActivePlayer is not int slot || !SupportsGamepadVibration) return;
        float strength = source.DefaultVibrationStrength;
        Play(slot, strength, strength, duration, true);
    }

    public void StopGamepadVibration()
    {
        VerifyAccess();
        if (ActivePlayer is int slot && effects[slot] is { FollowActive: true }) Stop(slot);
    }

    internal bool Play(int slot, float low, float high, TimeSpan duration, bool followActive = false)
    {
        VerifyAccess();
        if (!float.IsFinite(low) || low < 0 || low > 1) throw new ArgumentOutOfRangeException(nameof(low));
        if (!float.IsFinite(high) || high < 0 || high > 1) throw new ArgumentOutOfRangeException(nameof(high));
        var pad = Players[slot];
        if (!pad.IsConnected || pad.IsKeyboard) return false;
        if (duration <= TimeSpan.Zero || (low == 0 && high == 0))
        {
            effects[slot] = null;
            return source.SetGamepadVibration(pad.DeviceId, 0, 0, TimeSpan.Zero);
        }
        if (registry.GetBool("input.vibration") == false) return false;
        long now = clock.GetTimestamp();
        duration = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(duration.TotalMilliseconds), 1, 5000));
        if (followActive && effects[slot] is Effect { FollowActive: true } current &&
            clock.GetElapsedTime(current.Start, now) + duration <= current.Duration) return true;

        // Register before calling native code so even a throwing start can be silenced during cleanup.
        var previous = effects[slot];
        effects[slot] = new Effect(pad.DeviceId, now, duration, followActive);
        if (source.SetGamepadVibration(pad.DeviceId, low, high, duration)) return true;
        effects[slot] = previous;
        return false;
    }

    private void Stop(int slot)
    {
        if (effects[slot] is not Effect effect) return;
        effects[slot] = null;
        source.SetGamepadVibration(effect.Device, 0, 0, TimeSpan.Zero);
    }

    internal void Disable()
    {
        ActivePlayer = null;
        Players = default;
    }

    internal void Reset(DisposalBatch cleanup)
    {
        Disable();
        for (int i = 0; i < effects.Length; i++)
        {
            if (effects[i] == null) continue;
            int slot = i;
            cleanup.Run(() => Stop(slot));
        }
    }
}
