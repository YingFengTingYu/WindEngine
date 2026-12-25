using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Hosts.SDL2
{
    internal static unsafe partial class SdlNative
    {
        // The same module name can be selected by NativeAOT DirectPInvoke.
        private const string LibraryName = "SDL2";

        internal const uint InitAudio = 0x00000010;
        internal const uint InitVideo = 0x00000020;
        internal const uint InitGameController = 0x00002000;
        internal const uint InitEvents = 0x00004000;
        internal const uint InitSensor = 0x00008000;
        internal const int WindowPositionCentered = 0x2FFF0000;
        internal const byte Pressed = 1;
        internal const byte ButtonLeft = 1;
        internal const byte ButtonMiddle = 2;
        internal const byte ButtonRight = 3;
        internal const byte ButtonX1 = 4;
        internal const byte ButtonX2 = 5;
        internal const int AudioAllowFrequencyChange = 1;
        internal static ushort AudioS16System => BitConverter.IsLittleEndian ? (ushort)0x8010 : (ushort)0x9010;
        internal static uint PixelFormatRgba32 => BitConverter.IsLittleEndian ? 0x16762004u : 0x16462004u;

        static SdlNative()
        {
            NativeLibrary.SetDllImportResolver(typeof(SdlNative).Assembly, ResolveLibrary);
        }

        private static nint ResolveLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (libraryName != LibraryName)
            {
                return 0;
            }

            string runtimeIdentifier = RuntimeInformation.RuntimeIdentifier;
            string fileName;
            if (OperatingSystem.IsWindows())
            {
                fileName = "SDL2.dll";
            }
            else if (OperatingSystem.IsMacOS())
            {
                runtimeIdentifier = "osx";
                fileName = "libSDL2-2.0.dylib";
            }
            else if (OperatingSystem.IsLinux())
            {
                fileName = "libSDL2-2.0.so";
            }
            else
            {
                return 0;
            }

            // Portable source builds keep the native binaries in RID-specific directories.
            string bundledPath = Path.Combine(AppContext.BaseDirectory, "runtimes", runtimeIdentifier, "native", fileName);
            if (NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, fileName), out nint handle)
                || NativeLibrary.TryLoad(bundledPath, out handle)
                || NativeLibrary.TryLoad(fileName, assembly, searchPath, out handle))
            {
                return handle;
            }

            return OperatingSystem.IsLinux() && NativeLibrary.TryLoad("libSDL2-2.0.so.0", assembly, searchPath, out handle) ? handle : 0;
        }

        internal static string GetErrorMessage() => Marshal.PtrToStringUTF8((nint)GetError()) ?? string.Empty;

        [LibraryImport(LibraryName, EntryPoint = "SDL_Init")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int Init(uint flags);

        [LibraryImport(LibraryName, EntryPoint = "SDL_InitSubSystem")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int InitSubSystem(uint flags);

        [LibraryImport(LibraryName, EntryPoint = "SDL_QuitSubSystem")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void QuitSubSystem(uint flags);

        [LibraryImport(LibraryName, EntryPoint = "SDL_Quit")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void Quit();

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetVersion")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GetVersion(out SdlVersion version);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetError")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte* GetError();

        [LibraryImport(LibraryName, EntryPoint = "SDL_free")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void Free(void* memory);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetPreferredLocales")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlLocale* GetPreferredLocales();

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetHint", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool SetHint(string name, string value);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetHintWithPriority", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool SetHintWithPriority(string name, string value, SdlHintPriority priority);

        [LibraryImport(LibraryName, EntryPoint = "SDL_OpenURL", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int OpenUrl(string url);

        [LibraryImport(LibraryName, EntryPoint = "SDL_ShowSimpleMessageBox", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int ShowSimpleMessageBox(SdlMessageBoxFlags flags, string title, string message, SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CreateWindow", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlWindow* CreateWindow(string title, int x, int y, int width, int height, SdlWindowFlags flags);

        [LibraryImport(LibraryName, EntryPoint = "SDL_DestroyWindow")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void DestroyWindow(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetWindowWMInfo")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool GetWindowWmInfo(SdlWindow* window, ref SdlSysWmInfo info);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetWindowSize")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GetWindowSize(SdlWindow* window, out int width, out int height);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetWindowPosition")]
        internal static partial void GetWindowPosition(SdlWindow* window, out int x, out int y);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetWindowSize")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SetWindowSize(SdlWindow* window, int width, int height);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetWindowFlags")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlWindowFlags GetWindowFlags(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetWindowFullscreen")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int SetWindowFullscreen(SdlWindow* window, SdlWindowFlags flags);

        [LibraryImport(LibraryName, EntryPoint = "SDL_ShowWindow")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void ShowWindow(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_RaiseWindow")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void RaiseWindow(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetWindowTitle", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SetWindowTitle(SdlWindow* window, string title);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetWindowIcon")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SetWindowIcon(SdlWindow* window, SdlSurface* icon);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetWindowDisplayIndex")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GetWindowDisplayIndex(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetCurrentDisplayMode")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GetCurrentDisplayMode(int displayIndex, out SdlDisplayMode mode);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CreateRGBSurfaceWithFormatFrom")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlSurface* CreateRgbSurfaceWithFormatFrom(void* pixels, int width, int height, int depth, int pitch, uint format);

        [LibraryImport(LibraryName, EntryPoint = "SDL_FreeSurface")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void FreeSurface(SdlSurface* surface);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CreateSystemCursor")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlCursor* CreateSystemCursor(SdlSystemCursor cursor);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CreateColorCursor")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlCursor* CreateColorCursor(SdlSurface* surface, int hotX, int hotY);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetCursor")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SetCursor(SdlCursor* cursor);

        [LibraryImport(LibraryName, EntryPoint = "SDL_FreeCursor")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void FreeCursor(SdlCursor* cursor);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CaptureMouse")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int CaptureMouse(SdlBool enabled);

        [LibraryImport(LibraryName, EntryPoint = "SDL_PollEvent")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int PollEvent(ref SdlEvent sdlEvent);

        [LibraryImport(LibraryName, EntryPoint = "SDL_PeepEvents")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int PeepEvents(ref SdlEvent sdlEvent, int count, SdlEventAction action, SdlEventType minType, SdlEventType maxType);

        [LibraryImport(LibraryName, EntryPoint = "SDL_StartTextInput")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void StartTextInput();

        [LibraryImport(LibraryName, EntryPoint = "SDL_StopTextInput")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void StopTextInput();

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetTextInputRect")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SetTextInputRect(in SdlRect rect);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetClipboardText")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial byte* GetClipboardText();

        [LibraryImport(LibraryName, EntryPoint = "SDL_SetClipboardText", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int SetClipboardText(string text);

        [LibraryImport(LibraryName, EntryPoint = "SDL_NumJoysticks")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int NumJoysticks();

        [LibraryImport(LibraryName, EntryPoint = "SDL_IsGameController")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool IsGameController(int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerOpen")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlGameController* GameControllerOpen(int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerClose")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GameControllerClose(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetJoystick")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlJoystick* GameControllerGetJoystick(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_JoystickInstanceID")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int JoystickInstanceId(SdlJoystick* joystick);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetAttached")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool GameControllerGetAttached(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetType")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlGameControllerType GameControllerGetType(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerName")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial byte* GameControllerName(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetVendor")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial ushort GameControllerGetVendor(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetProduct")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial ushort GameControllerGetProduct(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetButton")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial byte GameControllerGetButton(SdlGameController* controller, SdlGameControllerButton button);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerGetAxis")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial short GameControllerGetAxis(SdlGameController* controller, SdlGameControllerAxis axis);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerHasButton")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool GameControllerHasButton(SdlGameController* controller, SdlGameControllerButton button);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerHasAxis")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool GameControllerHasAxis(SdlGameController* controller, SdlGameControllerAxis axis);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerHasRumble")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool GameControllerHasRumble(SdlGameController* controller);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GameControllerRumble")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GameControllerRumble(SdlGameController* controller, ushort lowFrequency, ushort highFrequency, uint durationMs);

        [LibraryImport(LibraryName, EntryPoint = "SDL_NumSensors")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int NumSensors();

        [LibraryImport(LibraryName, EntryPoint = "SDL_SensorGetDeviceType")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlSensorType SensorGetDeviceType(int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SensorOpen")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlSensor* SensorOpen(int deviceIndex);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SensorGetInstanceID")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int SensorGetInstanceId(SdlSensor* sensor);

        [LibraryImport(LibraryName, EntryPoint = "SDL_SensorClose")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void SensorClose(SdlSensor* sensor);

        [LibraryImport(LibraryName, EntryPoint = "SDL_OpenAudioDevice")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial uint OpenAudioDevice(byte* device, int capture, in SdlAudioSpec desired, out SdlAudioSpec obtained, int allowedChanges);

        [LibraryImport(LibraryName, EntryPoint = "SDL_PauseAudioDevice")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void PauseAudioDevice(uint device, int pause);

        [LibraryImport(LibraryName, EntryPoint = "SDL_CloseAudioDevice")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void CloseAudioDevice(uint device);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GetAudioDeviceStatus")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlAudioStatus GetAudioDeviceStatus(uint device);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_GetProcAddress", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial nint GlGetProcAddress(string name);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_SetAttribute")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GlSetAttribute(SdlGlAttribute attribute, int value);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_CreateContext")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void* GlCreateContext(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_DeleteContext")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GlDeleteContext(void* context);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_MakeCurrent")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GlMakeCurrent(SdlWindow* window, void* context);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_SetSwapInterval")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GlSetSwapInterval(int interval);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_GetSwapInterval")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int GlGetSwapInterval();

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_GetDrawableSize")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GlGetDrawableSize(SdlWindow* window, out int width, out int height);

        [LibraryImport(LibraryName, EntryPoint = "SDL_GL_SwapWindow")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void GlSwapWindow(SdlWindow* window);

        [LibraryImport(LibraryName, EntryPoint = "SDL_Vulkan_LoadLibrary", StringMarshalling = StringMarshalling.Utf8)]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial int VulkanLoadLibrary(string path);

        [LibraryImport(LibraryName, EntryPoint = "SDL_Vulkan_UnloadLibrary")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void VulkanUnloadLibrary();

        [LibraryImport(LibraryName, EntryPoint = "SDL_Vulkan_GetDrawableSize")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial void VulkanGetDrawableSize(SdlWindow* window, out int width, out int height);

        [LibraryImport(LibraryName, EntryPoint = "SDL_Vulkan_GetInstanceExtensions")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool VulkanGetInstanceExtensions(SdlWindow* window, ref uint count, byte** names);

        [LibraryImport(LibraryName, EntryPoint = "SDL_Vulkan_CreateSurface")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        internal static partial SdlBool VulkanCreateSurface(SdlWindow* window, nint instance, out ulong surface);
    }
}
