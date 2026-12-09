namespace WindEngine.Platforms.Windows;

internal sealed unsafe class Win32TouchKeyboard
{
    private const string InputPaneClass = "Windows.UI.ViewManagement.InputPane";
    private const int FirstInspectableMethod = 6;
    private static readonly Guid InputPaneInteropId = new("75cf2c57-9195-4931-8332-f0b409e916af");
    private static readonly Guid InputPane2Id = new("8a6b3f26-7090-4793-944c-c3f2cde26276");
    private readonly Lock gate = new();
    private (nint Window, bool Visible)? pendingRequest;
    private bool workerRunning;
    private nint keyboardWindow;

    internal void SetVisible(nint window, bool visible)
    {
        // IInputPaneInterop is available to desktop apps from Windows 10 version 1607.
        if (window == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393)) return;

        lock (this.gate)
        {
            this.pendingRequest = (window, visible);
            if (this.workerRunning) return;

            // InputPane activation requires STA. Let the window owner keep pumping messages
            // while the apartment calls into Windows.
            var worker = new Thread(ProcessRequests) { IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA);
            this.workerRunning = true;
            worker.Start();
        }
    }

    private void ProcessRequests()
    {
        while (true)
        {
            (nint Window, bool Visible) request;
            lock (this.gate)
            {
                if (this.pendingRequest is not { } pending)
                {
                    this.workerRunning = false;
                    return;
                }

                request = pending;
                this.pendingRequest = null;
            }

            if (request.Visible)
            {
                if (TrySetVisible(request.Window, visible: true)) this.keyboardWindow = request.Window;
            }
            else if (this.keyboardWindow == request.Window)
            {
                this.keyboardWindow = 0;
                TrySetVisible(request.Window, visible: false);
            }
        }
    }

    private static bool TrySetVisible(nint window, bool visible)
    {
        if (Win32WinRtActivation.Instance is not { } api || api.Initialize(0) < 0) return false; // RO_INIT_SINGLETHREADED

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
            api.Uninitialize();
        }
    }

    private static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)instance)[2])(instance);
    }
}
