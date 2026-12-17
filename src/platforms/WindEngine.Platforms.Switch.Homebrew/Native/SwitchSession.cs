using System.Runtime.InteropServices;
using static Libnx.Nx;
using NX = Libnx;

namespace WindEngine.Platforms.Switch.Homebrew;

// These services are process-wide. Release them only after the host's workers have stopped.
internal sealed class SwitchSession : IDisposable
{
    private static int inUse;
    private bool mounted, network, input, locked, disposed;

    public SwitchSession()
    {
        if (Interlocked.Exchange(ref inUse, 1) != 0)
            throw new InvalidOperationException("Only one Switch host can own libnx.");
        try
        {
            if ((int)appletGetAppletType() != AppletType_Application)
            {
                SwitchNative.ShowError("This application requires full application mode.",
                    "Hold R while launching a game to open hbmenu, then launch this application.");
                throw new InvalidOperationException("Full application mode is required.");
            }

            uint result = romfsInit();
            if (result != 0)
            {
                SwitchNative.ShowError("Could not mount application resources.", "The application package must contain its RomFS.");
                throw new IOException($"romfsInit failed (0x{result:X8}).");
            }
            mounted = true;
            network = socketInitializeDefault() == 0;
            SwitchNative.InitializeInput();
            input = true;
            result = appletSetFocusHandlingMode(NX.AppletFocusHandlingMode.AppletFocusHandlingMode_NoSuspend);
            if (result == 0) result = appletLockExit();
            if (result != 0) throw new IOException($"Cannot configure applet lifecycle (0x{result:X8}).");
            locked = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (input) SwitchNative.ShutdownInput();
        if (locked) appletUnlockExit();
        if (network)
        {
            SystemNative_LibnxQuiesceSocketEvents();
            socketExit();
        }
        if (mounted) romfsExit();
        Volatile.Write(ref inUse, 0);
    }

    // NativeAOT PAL owns the socket event threads.
    [DllImport("__Internal")]
    private static extern void SystemNative_LibnxQuiesceSocketEvents();
}
