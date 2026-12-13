using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Tizen;

internal static partial class TizenEgl
{
    // Only the TV's platform EGL/GLES loader is consulted. Never ship a replacement driver.
    private static readonly Lazy<nint> Egl = new(() => LoadSystem("libEGL.so.1", "libEGL.so"));
    private static readonly Lazy<nint> Gles = new(() => LoadSystem("libGLESv2.so.2", "libGLESv2.so"));

    private static nint LoadSystem(params string[] names)
    {
        foreach (string name in names)
            if (NativeLibrary.TryLoad(name, typeof(TizenEgl).Assembly, DllImportSearchPath.SafeDirectories, out nint handle))
                return handle;
        throw new DllNotFoundException($"Tizen does not expose the system {names[0]} driver.");
    }

    static TizenEgl() => NativeLibrary.SetDllImportResolver(typeof(TizenEgl).Assembly,
        (name, _, _) => name == "WindEngine_Tizen_System_EGL" ? Egl.Value : 0);
    public static nint GetProcAddress(string name)
    {
        nint address = eglGetProcAddress(name);
        if (address == 0 && NativeLibrary.TryGetExport(Gles.Value, name, out nint found)) address = found;
        return address;
    }

    public static (int Width, int Height) GetDrawableSize(int fallbackWidth, int fallbackHeight)
    {
        nint display = eglGetCurrentDisplay(), surface = eglGetCurrentSurface(0x3059); // EGL_DRAW
        if (display != 0 && surface != 0 && eglQuerySurface(display, surface, 0x3057, out int width) != 0 &&
            eglQuerySurface(display, surface, 0x3056, out int height) != 0 && width > 0 && height > 0)
            return (width, height);
        return (fallbackWidth, fallbackHeight);
    }

    [LibraryImport("WindEngine_Tizen_System_EGL", StringMarshalling = StringMarshalling.Utf8)] private static partial nint eglGetProcAddress(string name);
    [LibraryImport("WindEngine_Tizen_System_EGL")] private static partial nint eglGetCurrentDisplay();
    [LibraryImport("WindEngine_Tizen_System_EGL")] private static partial nint eglGetCurrentSurface(int readdraw);
    [LibraryImport("WindEngine_Tizen_System_EGL")] private static partial int eglQuerySurface(nint display, nint surface, int attribute, out int value);
}
