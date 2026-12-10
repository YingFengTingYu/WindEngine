using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.UI.Core;
using WinRT;

namespace WindEngine.Platforms.Accessibility;

// CsWinRT supplies IInspectable and the COM identity for CoreWindow's provider request.
// The UI Automation interfaces use the same NativeAOT-compatible vtables as the Win32 host.
internal class UiaProviderWinRtType : IWinRTExposedTypeDetails
{
    internal static readonly ComWrappers.ComInterfaceEntry[] Entries =
    [
        Entry<IRawElementProviderSimple>(), Entry<IRawElementProviderFragment>(), Entry<IInvokeProvider>(),
        Entry<IToggleProvider>(), Entry<IRangeValueProvider>(), Entry<IValueProvider>(), Entry<IScrollItemProvider>()
    ];

    public virtual ComWrappers.ComInterfaceEntry[] GetExposedInterfaces() => Entries;

    protected static unsafe ComWrappers.ComInterfaceEntry Entry<T>()
    {
        var details = StrategyBasedComWrappers.DefaultIUnknownInterfaceDetailsStrategy.GetIUnknownDerivedDetails(typeof(T).TypeHandle);
        return new() { IID = details.Iid, Vtable = (nint)details.ManagedVirtualMethodTable };
    }
}

internal sealed class UiaRootWinRtType : UiaProviderWinRtType
{
    private static readonly ComWrappers.ComInterfaceEntry[] RootEntries =
        [.. Entries, Entry<IRawElementProviderFragmentRoot>()];

    public override ComWrappers.ComInterfaceEntry[] GetExposedInterfaces() => RootEntries;
}

internal static class UwpAccessibility
{
    internal static Func<nint> GetHostProvider(CoreWindow window)
    {
        object provider = window.AutomationHostProvider;
        if (provider == null) return null;
        return () =>
        {
            using var reference = MarshalInspectable<object>.CreateMarshaler(provider);
            return reference.TryAs(typeof(IRawElementProviderSimple).GUID, out nint pointer) >= 0 ? pointer : 0;
        };
    }

    internal static unsafe nint GetWindowHandle(CoreWindow window)
    {
        using var windowReference = MarshalInspectable<CoreWindow>.CreateMarshaler(window);
        if (windowReference.TryAs(new Guid("45D64A29-A63E-4CB6-B498-5781D298CB4F"), out nint interop) < 0) return 0;
        try
        {
            nint handle = 0;
            void** methods = *(void***)interop;
            var getWindowHandle = (delegate* unmanaged[Stdcall]<nint, nint*, int>)methods[3];
            return getWindowHandle(interop, &handle) >= 0 ? handle : 0;
        }
        finally { Marshal.Release(interop); }
    }
}
