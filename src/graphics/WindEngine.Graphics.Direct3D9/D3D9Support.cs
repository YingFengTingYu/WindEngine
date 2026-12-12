namespace WindEngine.Graphics.Direct3D9;

public static class D3D9Support
{
    public static bool TryProbe(out string unavailableReason)
    {
        unavailableReason = null;
        return true;
    }
}
