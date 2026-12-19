namespace WindEngine.Graphics.Metal;

/// <summary>Command submission for a single Metal driver.</summary>
public enum MetalCommandMode
{
    Auto,
    Classic,
    Metal4
}

/// <summary>Optional compatibility limits and diagnostics. The default negotiates capabilities and collects no statistics.</summary>
public readonly record struct MetalDriverOptions
{
    /// <summary>Upper bound in ShaderApiVersion units (e.g. 120 for MSL 1.2). Null uses the SDK default.</summary>
    public uint? MaxShaderApiVersion { get; init; }
    public MetalCommandMode CommandMode { get; init; }
    /// <summary>Log draw and upload statistics every N frames. Zero disables logging.</summary>
    public int FrameStatsInterval { get; init; }
    /// <summary>Number of frames per timing report. Use at least two frames, or zero to disable sampling.</summary>
    public int TimingSampleFrames { get; init; }

    internal void Validate()
    {
        if (MaxShaderApiVersion is uint api && (api is < 100 or > 490 || api % 10 != 0))
            throw new ArgumentOutOfRangeException(nameof(MaxShaderApiVersion));
        if (CommandMode is not (MetalCommandMode.Auto or MetalCommandMode.Classic or MetalCommandMode.Metal4))
            throw new ArgumentOutOfRangeException(nameof(CommandMode));
        ArgumentOutOfRangeException.ThrowIfNegative(FrameStatsInterval);
        if (TimingSampleFrames is < 0 or 1) throw new ArgumentOutOfRangeException(nameof(TimingSampleFrames));
    }

    internal bool UseMetal4(bool available, uint api) => CommandMode switch
    {
        MetalCommandMode.Classic => false,
        MetalCommandMode.Metal4 when !available => throw new NotSupportedException("Metal 4 command submission is unavailable on this device."),
        MetalCommandMode.Metal4 => true,
        _ => available && api >= 400
    };
}
