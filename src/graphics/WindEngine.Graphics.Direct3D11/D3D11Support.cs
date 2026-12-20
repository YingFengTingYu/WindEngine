using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D11;

public static class D3D11Support
{
    public static bool TryProbe([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? unavailableReason)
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
