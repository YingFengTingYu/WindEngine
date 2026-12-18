using WindEngine.App;
#nullable enable annotations
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Hosts.SDL3.Accessibility;

namespace WindEngine.Hosts.SDL3
{
    internal sealed unsafe partial class SdlWindowsAccessibility : IDisposable
    {
        private const uint GetObject = 0x003d;
        private const uint NonClientDestroy = 0x0082;
        private readonly SdlHost host;
        private readonly nint window;
        private readonly WindowsUiAutomation automation;
        private GCHandle handle;
        private bool returnedProvider;

        private SdlWindowsAccessibility(SdlHost host, Application app, nint window)
        {
            this.host = host;
            this.window = window;
            automation = new(window, app);
        }

        internal static SdlWindowsAccessibility? TryCreate(SdlHost host, Application app)
        {
            nint window = host.NativeVideoWindowHandle;
            if (window == 0)
            {
                return null;
            }

            var instance = new SdlWindowsAccessibility(host, app, window);
            instance.handle = GCHandle.Alloc(instance);
            nuint id = (nuint)GCHandle.ToIntPtr(instance.handle);
            if (SetWindowSubclass(window, &WindowProc, id, id) != 0)
            {
                return instance;
            }

            instance.handle.Free();
            instance.automation.Dispose();
            return null;
        }

        internal void Update(int width, int height, bool visible, bool focused) =>
            automation.Update(width, height, visible, focused);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static nint WindowProc(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
        {
            var instance = (SdlWindowsAccessibility)GCHandle.FromIntPtr((nint)data).Target!;
            if (message == NonClientDestroy)
            {
                instance.Dispose();
            }
            else if (message == GetObject && unchecked((int)lParam) == -25)
            {
                try
                {
                    var root = instance.automation.GetRoot(instance.host.DrawableWidth, instance.host.DrawableHeight,
                        IsWindowVisible(window) != 0 && IsIconic(window) == 0, instance.host.IsActive);
                    nint provider = root.GetInterface<IRawElementProviderSimple>();
                    try
                    {
                        instance.returnedProvider = true;
                        return UiaNative.UiaReturnRawElementProvider(window, (nint)wParam, lParam, provider);
                    }
                    finally { Marshal.Release(provider); }
                }
                catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
            }
            return DefSubclassProc(window, message, wParam, lParam);
        }

        public void Dispose()
        {
            if (!handle.IsAllocated)
            {
                return;
            }

            RemoveWindowSubclass(window, &WindowProc, (nuint)GCHandle.ToIntPtr(handle));
            if (returnedProvider)
            {
                UiaNative.UiaReturnRawElementProvider(window, 0, 0, 0);
            }

            automation.Dispose();
            handle.Free();
        }

        [LibraryImport("comctl32.dll")]
        private static partial int SetWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc,
            nuint id, nuint data);
        [LibraryImport("comctl32.dll")]
        private static partial int RemoveWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc, nuint id);
        [LibraryImport("comctl32.dll")]
        private static partial nint DefSubclassProc(nint window, uint message, nuint wParam, nint lParam);
        [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint window);
        [LibraryImport("user32.dll")] private static partial int IsIconic(nint window);
    }
}
