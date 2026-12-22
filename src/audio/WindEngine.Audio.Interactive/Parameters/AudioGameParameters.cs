using System.Runtime.InteropServices;

namespace WindEngine.Audio.Interactive;

public sealed partial class AudioEventPlayer
{
    private readonly HashSet<uint> knownParameters;
    private readonly Dictionary<uint, double> parameterValues = [];
    private readonly Dictionary<uint, AudioParameterRamp> parameterRamps = [];

    /// <summary>Set a game parameter used by a compiled Switch or sound property curve.</summary>
    public bool SetGameParameter(uint parameterId, float value)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (!knownParameters.Contains(parameterId)) return false;

        parameterRamps.Remove(parameterId);
        ApplyParameterValue(parameterId, value);
        return true;
    }

    public bool SetGameParameter(uint parameterId, float value, ulong gameObjectId)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        if (!knownParameters.Contains(parameterId)) return false;

        var scope = GetObject(gameObjectId);
        scope.ParameterRamps.Remove(parameterId);
        scope.ParameterValues[parameterId] = value;
        UpdateObjectParameter(scope, parameterId);
        return true;
    }

    private bool ExecuteParameterAction(AudioEventAction action, AudioObjectPlayback postingObject)
    {
        var scope = action.IsGlobal ? null : postingObject;
        var ramps = scope?.ParameterRamps ?? parameterRamps;
        bool reset = action.Kind == "resetParameter";
        if (reset && !(scope?.ParameterValues ?? parameterValues).ContainsKey(action.Target)) return true;
        double current = ParameterValue(action.Target, scope);
        double target = reset
            ? scope is null ? catalog.GameParameters.GetValueOrDefault(action.Target) : ParameterValue(action.Target)
            : action.ParameterValue + (action.ParameterRange?.Sample(propertyRandom) ?? 0) + (action.Relative ? current : 0);
        target = Math.Clamp(target, -float.MaxValue, float.MaxValue);
        if (action.TransitionMs == 0 || current == target)
        {
            ramps.Remove(action.Target);
            ApplyActionValue(scope, action.Target, target, reset);
        }
        else
        {
            var duration = TimeSpan.FromMilliseconds(action.TransitionMs);
            // An object transition owns its starting value even if the global
            // value changes before the first Update that advances the ramp.
            (scope?.ParameterValues ?? parameterValues)[action.Target] = current;
            ramps[action.Target] = new(current, target, clock, duration, action.TransitionCurve, reset);
        }
        return true;
    }

    private void AdvanceParameters()
    {
        Advance(parameterRamps, null);
        foreach (var scope in AllObjects()) Advance(scope.ParameterRamps, scope);

        void Advance(Dictionary<uint, AudioParameterRamp> ramps, AudioObjectPlayback? scope)
        {
            foreach (var (parameter, ramp) in ramps.ToArray())
            {
                double elapsed = (clock - ramp.StartTime) / ramp.Duration;
                double value = AudioInterpolation.Between(ramp.Start, ramp.Target, elapsed, ramp.Curve);
                if (elapsed >= 1) ramps.Remove(parameter);
                ApplyActionValue(scope, parameter, value, ramp.Reset && elapsed >= 1);
            }
        }
    }

    private void ApplyActionValue(AudioObjectPlayback? scope, uint parameter, double value, bool reset)
    {
        if (scope is null)
        {
            if (!reset) ApplyParameterValue(parameter, value);
            else
            {
                parameterValues.Remove(parameter);
                foreach (var target in AllObjects())
                    if (!target.ParameterValues.ContainsKey(parameter)) UpdateObjectParameter(target, parameter);
            }
        }
        else
        {
            if (reset) scope.ParameterValues.Remove(parameter);
            else scope.ParameterValues[parameter] = value;
            UpdateObjectParameter(scope, parameter);
        }
    }

    private double ParameterValue(uint parameter, AudioObjectPlayback? scope = null)
    {
        if (scope is not null && scope.ParameterValues.TryGetValue(parameter, out double local)) return local;
        return parameterValues.TryGetValue(parameter, out double global)
            ? global : catalog.GameParameters.GetValueOrDefault(parameter);
    }

    private void ApplyParameterValue(uint parameter, double value)
    {
        parameterValues[parameter] = value;
        foreach (var scope in AllObjects())
        {
            if (!scope.ParameterValues.ContainsKey(parameter)) UpdateObjectParameter(scope, parameter);
        }
    }

    private void UpdateObjectParameter(AudioObjectPlayback scope, uint parameter)
    {
        foreach (var sound in sounds)
        {
            if (ReferenceEquals(sound.Scope, scope) && Array.Exists(sound.Curves, curve => curve.Parameter == parameter))
                ApplyVoiceProperties(sound);
        }
        double value = ParameterValue(parameter, scope);
        scope.Graph?.SetParameter(parameter, value);
        List<uint> changed = [];
        foreach (var binding in parameterSwitches[parameter])
        {
            uint selected = binding.SwitchAt((float)value);
            if (scope.Switches.TryGetValue(binding.Group, out uint previous) && previous == selected) continue;
            scope.Switches[binding.Group] = selected;
            changed.Add(binding.Group);
        }
        if (changed.Count != 0) RefreshObject(scope, changed.ToArray(), state: false);
    }

    private Dictionary<uint, double> CurrentParameters(AudioObjectPlayback? scope = null)
    {
        var values = catalog.GameParameters.ToDictionary(item => item.Key, item => (double)item.Value);
        foreach (var (parameter, value) in parameterValues) values[parameter] = value;
        if (scope is not null)
            foreach (var (parameter, value) in scope.ParameterValues) values[parameter] = value;
        return values;
    }

    private void ApplyVoiceProperties(PlayingSound sound)
    {
        var volumes = sound.Scope.EventVolumes;
        double decibels = sound.Decibels + volumes.At(catalog, sound.Route);
        double cents = sound.Cents + volumes.PitchAt(catalog, sound.Route);
        foreach (var curve in sound.Curves)
        {
            double amount = curve.Evaluate(ParameterValue(curve.Parameter, sound.Scope));
            if (curve.PropertyId == AudioRtpcCurve.Volume) decibels += amount;
            else if (curve.PropertyId == AudioRtpcCurve.Pitch) cents += amount;
        }
        double gain = (sound.MusicVoice ? MusicVolume : SoundVolume) * (sound.Playback?.Volume ?? 1);
        sound.Voice.SetVolume(Math.Clamp(Math.Pow(10, decibels / 20), 0, 1) * gain * sound.PauseGain * sound.EventGain *
            volumes.MuteGainAt(catalog, sound.Route));
        sound.Voice.AdjustPitch(Math.Clamp(cents / 100, -24, 24));
    }

}

internal readonly record struct AudioParameterRamp(double Start, double Target, TimeSpan StartTime,
    TimeSpan Duration, int Curve, bool Reset);
