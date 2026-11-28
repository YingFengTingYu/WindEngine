using System;
using System.Runtime.InteropServices;

public static class D3D11Support
{
    public static bool TryProbe(out string unavailableReason)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
        {
            unavailableReason = "D3D11 requires Windows 7 or later";
            return false;
        }

        if (!NativeLibrary.TryLoad("d3d11.dll", out IntPtr library))
        {
            unavailableReason = "d3d11.dll is unavailable";
            return false;
        }

        NativeLibrary.Free(library);
        unavailableReason = null;
        return true;
    }
}
