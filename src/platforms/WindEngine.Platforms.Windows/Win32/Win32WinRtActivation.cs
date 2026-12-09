#nullable enable
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows;

// Keep combase out of the executable's import table and resolve it on the first WinRT request.
internal sealed unsafe class Win32WinRtActivation
{
    internal static Win32WinRtActivation? Instance { get; } = Load();

    static Win32WinRtActivation() { }

    internal readonly delegate* unmanaged[Stdcall]<uint, int> Initialize;
    internal readonly delegate* unmanaged[Stdcall]<void> Uninitialize;
    internal readonly delegate* unmanaged[Stdcall]<char*, uint, nint*, int> CreateString;
    internal readonly delegate* unmanaged[Stdcall]<nint, int> DeleteString;
    internal readonly delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> GetFactory;

    private Win32WinRtActivation(nint initialize, nint uninitialize, nint createString, nint deleteString, nint getFactory)
    {
        Initialize = (delegate* unmanaged[Stdcall]<uint, int>)initialize;
        Uninitialize = (delegate* unmanaged[Stdcall]<void>)uninitialize;
        CreateString = (delegate* unmanaged[Stdcall]<char*, uint, nint*, int>)createString;
        DeleteString = (delegate* unmanaged[Stdcall]<nint, int>)deleteString;
        GetFactory = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)getFactory;
    }

    private static Win32WinRtActivation? Load()
    {
        if (!NativeLibrary.TryLoad("combase.dll", typeof(Win32WinRtActivation).Assembly, DllImportSearchPath.System32, out nint module))
            return null;

        if (NativeLibrary.TryGetExport(module, "RoInitialize", out nint initialize) &&
            NativeLibrary.TryGetExport(module, "RoUninitialize", out nint uninitialize) &&
            NativeLibrary.TryGetExport(module, "WindowsCreateString", out nint createString) &&
            NativeLibrary.TryGetExport(module, "WindowsDeleteString", out nint deleteString) &&
            NativeLibrary.TryGetExport(module, "RoGetActivationFactory", out nint getFactory))
        {
            return new(initialize, uninitialize, createString, deleteString, getFactory);
        }

        NativeLibrary.Free(module);
        return null;
    }
}
