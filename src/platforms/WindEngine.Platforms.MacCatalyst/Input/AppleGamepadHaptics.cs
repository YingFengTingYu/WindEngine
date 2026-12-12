using WindEngine.Input;
using System;
using System.Collections.Generic;
using CoreHaptics;
using Foundation;
using GameController;

namespace WindEngine.Platforms.MacCatalyst.Input;

internal sealed class AppleGamepadHaptics
{
    private readonly Dictionary<(nint Device, NSString Locality), Channel> channels = new();

    internal static GamepadCapabilities Describe(GCController pad)
    {
        if (pad?.ExtendedGamepad is not { } profile) return default;
        var localities = pad.Haptics?.SupportedLocalities;
        var mode = localities == null || localities.Count == 0 ? GamepadRumble.None :
            localities.Contains(GCHapticsLocality.LeftHandle) && localities.Contains(GCHapticsLocality.RightHandle)
                ? GamepadRumble.DualMotor : GamepadRumble.SingleChannel;
        InputGamePadButtons buttons = InputGamePadButtons.A | InputGamePadButtons.B | InputGamePadButtons.X | InputGamePadButtons.Y |
            InputGamePadButtons.DPadUp | InputGamePadButtons.DPadDown | InputGamePadButtons.DPadLeft | InputGamePadButtons.DPadRight |
            InputGamePadButtons.LeftShoulder | InputGamePadButtons.RightShoulder;
        if (profile.ButtonMenu != null) buttons |= InputGamePadButtons.Start;
        if (profile.ButtonOptions != null) buttons |= InputGamePadButtons.Back;
        if (profile.LeftThumbstickButton != null) buttons |= InputGamePadButtons.LeftStick;
        if (profile.RightThumbstickButton != null) buttons |= InputGamePadButtons.RightStick;
        return new(true, pad.VendorName, mode, buttons, GamepadAxes.All);
    }

    internal bool Play(GCController pad, float low, float high, TimeSpan duration)
    {
        var mode = Describe(pad).Rumble;
        if (mode == GamepadRumble.None) return false;
        try
        {
            if (mode == GamepadRumble.SingleChannel)
                return Set(GCHapticsLocality.Default, Math.Max(low, high));
            bool left = Set(GCHapticsLocality.LeftHandle, low);
            bool right = Set(GCHapticsLocality.RightHandle, high);
            if (left && right) return true;
            Stop(pad.Handle);
        }
        catch (Exception)
        {
            Stop(pad.Handle);
        }
        return false;

        bool Set(NSString locality, float strength)
        {
            var key = (pad.Handle, locality);
            if (channels.Remove(key, out var previous)) previous.Dispose();
            if (duration <= TimeSpan.Zero || strength <= 0) return true;
            if (pad.Haptics?.CreateEngine(locality) is not CHHapticEngine engine) return false;
            Channel channel = new(engine);
            channels.Add(key, channel);
            engine.PlaysHapticsOnly = true;
            engine.AutoShutdownEnabled = true;
            if (!engine.Start(out _)) { channels.Remove(key); channel.Dispose(); return false; }
            using CHHapticEventParameter intensity = new(CHHapticEventParameterId.HapticIntensity, strength);
            using CHHapticEvent pulse = new(CHHapticEventType.HapticContinuous, [intensity], 0, Math.Clamp(duration.TotalSeconds, 0.001, 5));
            using CHHapticPattern pattern = new([pulse], Array.Empty<CHHapticDynamicParameter>(), out _);
            channel.Player = engine.CreatePlayer(pattern, out _);
            if (channel.Player?.Start(0, out _) == true) return true;
            channels.Remove(key);
            channel.Dispose();
            return false;
        }
    }

    internal void Stop(nint handle)
    {
        foreach (var key in channels.Keys)
            if (key.Device == handle && channels.Remove(key, out var channel)) channel.Dispose();
    }

    internal void Clear()
    {
        foreach (var channel in channels.Values) channel.Dispose();
        channels.Clear();
    }

    private sealed class Channel(CHHapticEngine engine) : IDisposable
    {
        internal ICHHapticPatternPlayer Player;
        public void Dispose()
        {
            Player?.Stop(0, out _);
            Player?.Dispose();
            engine.Stop(completionHandler: null);
            engine.Dispose();
        }
    }
}
