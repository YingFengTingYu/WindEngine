namespace WindEngine.Graphics.Direct3D9;

/// <summary>Restrict the driver to a subset of actual hardware capabilities, including for compatibility tests.</summary>
public sealed class D3D9CompatibilityOptions
{
    public bool ForcePowerOfTwo { get; init; }
    public bool DisableShaders { get; init; }
    public bool DisableVertexBuffers { get; init; }
    public int MaxPrimitivesPerBatch { get; init; } = int.MaxValue;
}
