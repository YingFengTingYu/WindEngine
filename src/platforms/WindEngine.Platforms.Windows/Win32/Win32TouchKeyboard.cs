using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows;

internal sealed unsafe class Win32TouchKeyboard
{
    private const string InputPaneClass = "Windows.UI.ViewManagement.InputPane";
    private const int FirstInspectableMethod = 6;
    private static readonly Guid InputPaneInteropId = new("75cf2c57-9195-4931-8332-f0b409e916af");
    private static readonly Guid InputPane2Id = new("8a6b3f26-7090-4793-944c-c3f2cde26276");
    private static readonly Guid FrameworkInputPaneClass = new("d5120aa3-46ba-44c5-822d-ca8092c1fc72");
    private static readonly Guid FrameworkInputPaneId = new("5752238b-24f0-495a-82f1-2fd593056796");
    private readonly object gate = new();
    private (nint Window, bool Visible)? pendingRequest;
    private bool workerRunning;
    private nint keyboardWindow;
    private bool tracking;
    private Win32Native.RECT? screenBounds;

    internal Win32Native.RECT? ScreenBounds { get { lock (gate) return screenBounds; } }

    internal void TrackLocation(bool active)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2)) return;
        lock (gate)
        {
            if (tracking == active) return;
            tracking = active;
            if (!active) screenBounds = default;
            WakeWorker();
        }
    }

    internal int GetOccludedHeight(nint window, int width, int height)
    {
        if (window == 0 || ScreenBounds is not { Width: > 0, Height: > 0 } pane) return 0;

        // Recompute against the current drawable when the window moves between monitors.
        Win32Native.POINT origin = default;
        if (!ClientToScreen(window, ref origin)) return 0;
        return OccludedHeight(pane, origin.x, origin.y, width, height);
    }

    internal static int OccludedHeight(Win32Native.RECT pane, int x, int y, int width, int height)
    {
        if (pane.Width <= 0 || pane.Height <= 0 || pane.right <= x || pane.left >= x + width ||
            pane.bottom <= y || pane.top >= y + height) return 0;
        return y + height - Math.Max(y, pane.top);
    }

    internal void SetVisible(nint window, bool visible)
    {
        // IInputPaneInterop is available to desktop apps from Windows 10 version 1607.
        if (window == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)) return;

        lock (this.gate)
        {
            this.pendingRequest = (window, visible);
            WakeWorker();
        }
    }

    private void WakeWorker()
    {
        if (workerRunning)
        {
            Monitor.Pulse(gate);
            return;
        }
        if (!tracking && pendingRequest == null) return;

        // Both pane interfaces require STA. Keep the window owner pumping messages.
        var worker = new Thread(ProcessRequests) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        workerRunning = true;
        worker.Start();
    }

    private void ProcessRequests()
    {
        if (Win32WinRtActivation.Instance is not { } api || api.Initialize(0) < 0)
        {
            lock (gate)
            {
                workerRunning = false;
                pendingRequest = null;
            }
            return;
        }

        nint framework = 0;
        try
        {
            // Visibility requests can be rejected, or the user can dismiss the keyboard independently.
            // IFrameworkInputPane::Location returns the actual rectangle in screen pixels.
            if (CoCreateInstance(in FrameworkInputPaneClass, 0, 1, in FrameworkInputPaneId, out framework) < 0)
                framework = 0;
            while (true)
            {
                (nint Window, bool Visible)? request;
                lock (gate)
                {
                    request = pendingRequest;
                    pendingRequest = null;
                    if (request == null && (!tracking || framework == 0))
                    {
                        workerRunning = false;
                        return;
                    }
                }

                if (request is { } change && (change.Visible || keyboardWindow == change.Window))
                {
                    bool accepted = TrySetVisible(api, change.Window, change.Visible);
                    if (!change.Visible) keyboardWindow = 0;
                    else if (accepted) keyboardWindow = change.Window;
                }

                if (framework == 0) continue;
                var location = (delegate* unmanaged[Stdcall]<nint, Win32Native.RECT*, int>)(*(nint**)framework)[6];
                Win32Native.RECT bounds = default;
                bool available = location(framework, &bounds) >= 0;
                lock (gate)
                {
                    if (!tracking) continue;
                    screenBounds = available ? bounds : null;
                    if (pendingRequest == null) Monitor.Wait(gate, 50);
                }
            }
        }
        finally
        {
            Release(framework);
            api.Uninitialize();
        }
    }

    private static bool TrySetVisible(Win32WinRtActivation api, nint window, bool visible)
    {
        nint className = 0, factory = 0, pane = 0;
        try
        {
            fixed (char* classNameText = InputPaneClass)
            {
                if (api.CreateString(classNameText, (uint)InputPaneClass.Length, &className) < 0) return false;
            }

            Guid interopId = InputPaneInteropId;
            if (api.GetFactory(className, &interopId, &factory) < 0 || factory == 0)
            {
                return false;
            }

            var getForWindow = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[FirstInspectableMethod];
            Guid paneId = InputPane2Id;
            if (getForWindow(factory, window, &paneId, &pane) < 0 || pane == 0) return false;

            // IInputPane2 has TryShow followed by TryHide. WinRT boolean is one byte.
            int method = visible ? FirstInspectableMethod : FirstInspectableMethod + 1;
            var setVisible = (delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(nint**)pane)[method];
            byte accepted = 0;
            return setVisible(pane, &accepted) >= 0 && accepted != 0;
        }
        finally
        {
            Release(pane);
            Release(factory);
            if (className != 0) api.DeleteString(className);
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ClientToScreen(nint window, ref Win32Native.POINT point);

    private static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)instance)[2])(instance);
    }
}
