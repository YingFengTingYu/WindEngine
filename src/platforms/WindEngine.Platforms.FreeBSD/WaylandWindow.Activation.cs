using System.Runtime.InteropServices;

namespace WindEngine.Platforms.FreeBSD;

internal sealed unsafe partial class WaylandWindow
{
    private uint activationName;
    private nint activation;

    internal void RequestActivation(string token)
    {
        // Wayland must get an activation token from the desktop's real click.
        if (surface == 0 || activationName == 0 || string.IsNullOrEmpty(token)) return;
        if (activation == 0) activation = Bind(activationName, Protocol.Activation, 1);
        nint utf8 = Marshal.StringToCoTaskMemUTF8(token);
        try
        {
            nint* args = stackalloc nint[2] { utf8, surface };
            _ = MarshalRequest(activation, 2, args);
        }
        finally { Marshal.FreeCoTaskMem(utf8); }
        _ = Flush();
    }
}
