using System;

public static class D3D12Support
{
    public static bool TryProbe(out string unavailableReason)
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
