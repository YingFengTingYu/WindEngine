using System.Runtime.InteropServices;

namespace WindEngine.Graphics.OpenGL
{
    public static unsafe partial class EglNative
    {
        private const string LibraryName = "libEGL";
        [LibraryImport(LibraryName, EntryPoint = "eglGetDisplay")]
        public static partial nint GetDisplay(nint displayId);
        [LibraryImport(LibraryName, EntryPoint = "eglGetPlatformDisplayEXT")]
        public static partial nint GetPlatformDisplayExt(uint platform, nint nativeDisplay, int* attributes);
        [LibraryImport(LibraryName, EntryPoint = "eglInitialize")]
        public static partial int Initialize(nint display, out int major, out int minor);
        [LibraryImport(LibraryName, EntryPoint = "eglChooseConfig")]
        public static partial int ChooseConfig(nint display, int* attributes, nint* configs, int configSize, int* configCount);
        [LibraryImport(LibraryName, EntryPoint = "eglGetConfigAttrib")]
        public static partial int GetConfigAttrib(nint display, nint config, int attribute, int* value);
        [LibraryImport(LibraryName, EntryPoint = "eglCreateContext")]
        public static partial nint CreateContext(nint display, nint config, nint sharedContext, int* attributes);
        [LibraryImport(LibraryName, EntryPoint = "eglCreateWindowSurface")]
        public static partial nint CreateWindowSurface(nint display, nint config, nint nativeWindow, int* attributes);
        [LibraryImport(LibraryName, EntryPoint = "eglMakeCurrent")]
        public static partial int MakeCurrent(nint display, nint drawSurface, nint readSurface, nint context);
        [LibraryImport(LibraryName, EntryPoint = "eglSwapBuffers")]
        public static partial int SwapBuffers(nint display, nint surface);
        [LibraryImport(LibraryName, EntryPoint = "eglSwapInterval")]
        public static partial int SwapInterval(nint display, int interval);
        [LibraryImport(LibraryName, EntryPoint = "eglDestroySurface")]
        public static partial int DestroySurface(nint display, nint surface);
        [LibraryImport(LibraryName, EntryPoint = "eglDestroyContext")]
        public static partial int DestroyContext(nint display, nint context);
        [LibraryImport(LibraryName, EntryPoint = "eglTerminate")]
        public static partial int Terminate(nint display);
        [LibraryImport(LibraryName, EntryPoint = "eglGetError")]
        public static partial int GetError();
        [LibraryImport(LibraryName, EntryPoint = "eglGetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
        public static partial nint GetProcAddress(string name);
    }
}
