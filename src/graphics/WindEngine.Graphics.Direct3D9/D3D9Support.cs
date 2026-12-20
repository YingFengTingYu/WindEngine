namespace WindEngine.Graphics.Direct3D9;

public static class D3D9Support
{
    public static bool TryProbe([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? unavailableReason)
    {
        unavailableReason = null;
        return true;
    }
}
