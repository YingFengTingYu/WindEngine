using System;

namespace WindEngine.Graphics.Direct3D12;

public static class D3D12Support
{
    public static bool TryProbe([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? unavailableReason)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            unavailableReason = "D3D12 requires Windows 10 or later";
            return false;
        }

        unavailableReason = null;
        return true;
    }
}
