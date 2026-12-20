using WindEngine.Input;
using WindEngine.Platforms.OpenHarmony.Interop;
using WindEngine.App;
using WindEngine.Audio.Decoding;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace WindEngine.Platforms.OpenHarmony
{
    /// <summary>Creates one engine session for one XComponent export object.</summary>
    public sealed unsafe class OpenHarmonyModule
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SurfaceCallback(OH_NativeXComponent* component, void* window);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FrameCallback(OH_NativeXComponent* component, ulong timestamp, ulong targetTimestamp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void HoverCallback(OH_NativeXComponent* component, [MarshalAs(UnmanagedType.I1)] bool hover);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate napi_value JsCallback(napi_env environment, napi_callback_info information);
        private readonly List<Delegate> delegates = new();
        private readonly Func<AppHostServices, Application> createApp;
        private readonly OpenHarmonyGraphicsDrivers drivers;
        private readonly MusicDecoderRegistry musicDecoders;
        private readonly napi_env environment;
        private readonly HarmonySpeech speech;
        private HarmonyInteraction interaction;
        private readonly AppLoop loop = new();
        private readonly OpenHarmonyLoopWake loopWake;
        private readonly OH_NativeXComponent* component;
        private OpenHarmonyHostOptions options;
        private OpenHarmonyHost host;
        private HarmonyAccessibility accessibility;
        private nint window;
        private volatile bool layoutFullScreen;
        private bool active = true;
        private bool failed;
        private bool disposed;
        private OH_NativeXComponent_Callback* surfaceCallbacks;
        private OH_NativeXComponent_MouseEvent_Callback* mouseCallbacks;
        private (int Width, int Height, UI.Geometry.UiThickness Insets) safeArea;
        private (int Left, int Top, int KeyboardHeight) textInputWindow;
        private OpenHarmonyJsDispatcher commands;
        private napi_ref systemLanguage;
        private GCHandle lifetime;
        private OpenHarmonyModule(napi_env environment, OH_NativeXComponent* component, Func<AppHostServices, Application> createApp, OpenHarmonyGraphicsDrivers drivers, MusicDecoderRegistry musicDecoders)
        {
            speech = new(Send);
            this.environment = environment;
            this.component = component;
            this.createApp = createApp;
            this.drivers = drivers;
            this.musicDecoders = musicDecoders;
            this.loopWake = new(environment, () => Guard(() =>
            {
                if (this.host != null)
                {
                    this.host.PumpLoop();
                }
                else
                {
                    this.loop.Pump();
                }
            }));
            this.loop.SetWakeCallback(this.loopWake.Request);
        }

        public static nint Initialize(nint environment, nint exports, Func<AppHostServices, Application> createApp, OpenHarmonyGraphicsDrivers? drivers = null, MusicDecoderRegistry? musicDecoders = null)
        {
            napi_env env = Unsafe.BitCast<nint, napi_env>(environment);
            napi_value value = Unsafe.BitCast<nint, napi_value>(exports);
            OpenHarmonyModule module = null;
            try
            {
                OH_NativeXComponent* component = null;
                napi_value native = default;
                fixed (byte* name = "__NATIVE_XCOMPONENT_OBJ__\0"u8)
                {
                    if (node_api.napi_get_named_property(env, value, (sbyte*)name, &native) == napi_status.napi_ok)
                    {
                        Check(node_api.napi_unwrap(env, native, (void**)&component));
                    }
                }

                module = new(env, component, createApp, drivers, musicDecoders);
                module.lifetime = GCHandle.Alloc(module);
                Check(ModuleNative.napi_add_env_cleanup_hook(env, &Cleanup, (void*)GCHandle.ToIntPtr(module.lifetime)));
                module.Export(value, "configure", module.Configure);
                module.Export(value, "layoutFullScreenChanged", module.LayoutFullScreenChanged);
                module.Export(value, "setActive", module.SetActive);
                module.Export(value, "updateGravity", module.UpdateGravity);
                module.Export(value, "setSafeAreaInsets", module.SetSafeAreaInsets);
                module.Export(value, "setTextInputWindow", module.SetTextInputWindow);
                module.Export(value, "speechVoices", module.SpeechVoices);
                module.Export(value, "speechCompleted", module.SpeechCompleted);
                module.Export(value, "notificationActivated", module.NotificationActivated);
                module.Export(value, "interactionCompleted", module.InteractionCompleted);
                module.Export(value, "key", module.Key);
                module.Export(value, "wheel", module.Wheel);
                module.Export(value, "dispose", module.DisposeFromJs);
                if (component != null)
                {
                    module.RegisterSurface();
                }
            }
            catch (Exception error)
            {
                Hilog.Error("WindEngine", error.ToString());
                module?.Stop();
            }

            return exports;
        }

        private void Export(napi_value exports, string name, JsCallback callback)
        {
            this.delegates.Add(callback);
            napi_value function = default;
            byte[] utf8 = Encoding.UTF8.GetBytes(name + '\0');
            fixed (byte* pointer = utf8)
            {
                Check(node_api.napi_create_function(this.environment, (sbyte*)pointer, (nuint)utf8.Length - 1, (delegate* unmanaged[Cdecl]<napi_env, napi_callback_info, napi_value>)Marshal.GetFunctionPointerForDelegate(callback), null, &function));
                Check(node_api.napi_set_named_property(this.environment, exports, (sbyte*)pointer, function));
            }
        }

        private delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> Pin(SurfaceCallback callback)
        {
            this.delegates.Add(callback);
            return (delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void>)Marshal.GetFunctionPointerForDelegate(callback);
        }

        private void RegisterSurface()
        {
            this.surfaceCallbacks = (OH_NativeXComponent_Callback*)NativeMemory.AllocZeroed((nuint)sizeof(OH_NativeXComponent_Callback));
            this.mouseCallbacks = (OH_NativeXComponent_MouseEvent_Callback*)NativeMemory.AllocZeroed((nuint)sizeof(OH_NativeXComponent_MouseEvent_Callback));
            this.surfaceCallbacks->OnSurfaceCreated = Pin((component, window) => Guard(() => SurfaceCreated((nint)window)));
            this.surfaceCallbacks->OnSurfaceChanged = Pin((component, window) => Guard(Resize));
            this.surfaceCallbacks->OnSurfaceDestroyed = Pin((component, window) => Guard(() =>
            {
                this.host?.DetachWindow();
                this.window = 0;
                this.accessibility?.Update(this.component, 0, 0, 0, false);
            }));
            this.surfaceCallbacks->DispatchTouchEvent = Pin((component, window) => Guard(Touch));
            this.mouseCallbacks->DispatchMouseEvent = Pin((component, window) => Guard(Mouse));
            HoverCallback hover = (component, hover) => Guard(() => this.host?.DispatchHover(hover));
            this.delegates.Add(hover);
            this.mouseCallbacks->DispatchHoverEvent = (delegate* unmanaged[Cdecl]<OH_NativeXComponent*, bool, void>)Marshal.GetFunctionPointerForDelegate(hover);
            FrameCallback frame = (component, time, target) => Guard(() => Frame(time / 1_000_000_000.0));
            this.delegates.Add(frame);
            Check(Ace.OH_NativeXComponent_RegisterCallback(this.component, this.surfaceCallbacks));
            Check(Ace.OH_NativeXComponent_RegisterMouseEventCallback(this.component, this.mouseCallbacks));
            Check(Ace.OH_NativeXComponent_RegisterKeyEventCallback(this.component, Pin((component, window) => Guard(NativeKey))));
            Check(Ace.OH_NativeXComponent_RegisterBlurEventCallback(this.component, Pin((component, window) => Guard(() => this.host?.ClearInput()))));
            Check(Ace.OH_NativeXComponent_RegisterOnFrameCallback(this.component, (delegate* unmanaged[Cdecl]<OH_NativeXComponent*, ulong, ulong, void>)Marshal.GetFunctionPointerForDelegate(frame)));
        }

        private void SurfaceCreated(nint window)
        {
            this.window = window;
            if (this.host != null)
            {
                (int width, int height) = Size();
                this.host.AttachWindow(window, width, height);
            }
        }

        private (int Width, int Height) Size()
        {
            ulong width = 0, height = 0;
            Check(Ace.OH_NativeXComponent_GetXComponentSize(this.component, (void*)this.window, &width, &height));
            return (checked((int)width), checked((int)height));
        }

        private void Resize()
        {
            if (this.window != 0 && this.host != null)
            {
                (int width, int height) = Size();
                this.host.Resize(width, height);
            }
        }

        private void Frame(double seconds)
        {
            if (this.window == 0 || this.options == null)
            {
                return;
            }

            if (this.host == null)
            {
                (int width, int height) = Size();
                this.host = new(this.window, width, height, this.createApp, this.options, Cursor, fullScreen => Send("fullScreen", new() { ["enabled"] = fullScreen }), enabled => Send("textInput", new() { ["enabled"] = enabled }), this.drivers, musicDecoders: this.musicDecoders, loop: this.loop);
                this.host.SetSafeAreaInsets(this.safeArea.Width, this.safeArea.Height, this.safeArea.Insets);
                this.host.TextInputHandler.SetWindowMetrics(textInputWindow.Left, textInputWindow.Top, textInputWindow.KeyboardHeight);
                this.host.SetActive(this.active);
                this.accessibility = HarmonyAccessibility.TryCreate(this.host.Application, this.component);
            }

            this.host.Frame(seconds);
            this.accessibility?.Update(this.component, this.window, this.host.BackBufferWidth, this.host.BackBufferHeight, this.active);
            if (this.host.Application.ExitRequested)
            {
                Send("exit", new());
                Stop();
            }
        }

        private void Touch()
        {
            if (this.host == null)
            {
                return;
            }

            OH_NativeXComponent_TouchEvent touch = default;
            Check(Ace.OH_NativeXComponent_GetTouchEvent(this.component, (void*)this.window, &touch));
            int count = (int)Math.Min(10u, touch.numPoints);
            Span<OH_NativeXComponent_TouchPointToolType> tools = stackalloc OH_NativeXComponent_TouchPointToolType[count];
            for (int index = 0; index < count; index++)
            {
                OH_NativeXComponent_TouchPointToolType tool = default;
                _ = Ace.OH_NativeXComponent_GetTouchPointToolType(this.component, (uint)index, &tool);
                tools[index] = tool;
            }

            this.host.DispatchTouch(touch, tools);
        }

        private void Mouse()
        {
            if (this.host == null)
            {
                return;
            }

            OH_NativeXComponent_MouseEvent mouse = default;
            Check(Ace.OH_NativeXComponent_GetMouseEvent(this.component, (void*)this.window, &mouse));
            this.host.DispatchMouse(mouse);
        }

        private void NativeKey()
        {
            OH_NativeXComponent_KeyEvent* key = null;
            if (this.host == null || Ace.OH_NativeXComponent_GetKeyEvent(this.component, &key) != 0 || key == null)
            {
                return;
            }

            int code = 0;
            OH_NativeXComponent_KeyAction action = default;
            Check(Ace.OH_NativeXComponent_GetKeyEventCode(key, &code));
            Check(Ace.OH_NativeXComponent_GetKeyEventAction(key, &action));
            if ((int)action is 0 or 1)
            {
                this.host.DispatchKeyboardInput(code, (int)action == 0);
            }
        }

        private napi_value Configure(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            napi_value[] args = Arguments(env, info, 8, allowMissingLastArgument: true);
            if (this.options != null)
            {
                throw new InvalidOperationException("The XComponent session is already configured.");
            }

            string directory = ReadString(env, args[0]);
            string resourceDirectory = ReadString(env, args[1]);
            int windowId = ReadInt(env, args[2]);
            int width = ReadInt(env, args[3]), height = ReadInt(env, args[4]);
            string cacheRoot = ReadString(env, args[6]);
            var nextInteraction = new HarmonyInteraction(loop, cacheRoot, Send);
            var nextOptions = new OpenHarmonyHostOptions(directory)
            {
                Speech = speech.Platform,
                ResourceDirectory = resourceDirectory,
                CacheRoot = cacheRoot,
                Interaction = nextInteraction.Create(),
                Notifications = nextInteraction.CreateNotifications(),
                OpenMicrophoneAsync = nextInteraction.OpenMicrophoneAsync,
                SystemLanguageProvider = GetSystemLanguage,
                LogicalWidth = width,
                LogicalHeight = height,
                ReadLayoutFullScreen = () => layoutFullScreen,
                WindowId = windowId
            };

            var nextCommands = new OpenHarmonyJsDispatcher(env, args[5]);
            napi_ref language = default;
            try
            {
                if (args.Length == 8) Check(node_api.napi_create_reference(env, args[7], 1, &language));
            }
            catch
            {
                nextCommands.Dispose();
                throw;
            }

            this.systemLanguage = language;
            this.commands = nextCommands;
            this.interaction = nextInteraction;
            this.options = nextOptions;
            Send("fullScreen", new() { ["enabled"] = nextOptions.FullScreen });
        });

        private string GetSystemLanguage()
        {
            if (this.disposed || this.systemLanguage.Pointer == 0) return null;

            napi_env env = this.environment;
            nint scope = 0;
            Check(ModuleNative.napi_open_handle_scope(env, &scope));
            try
            {
                napi_value callback = default, receiver = default, value = default;
                Check(node_api.napi_get_reference_value(env, this.systemLanguage, &callback));
                Check(node_api.napi_get_undefined(env, &receiver));
                napi_status status = node_api.napi_call_function(env, receiver, callback, 0, null, &value);
                if (status == napi_status.napi_pending_exception)
                {
                    _ = ModuleNative.napi_get_and_clear_last_exception(env, &value);
                    return null;
                }

                Check(status);
                return ReadString(env, value);
            }
            finally
            {
                _ = ModuleNative.napi_close_handle_scope(env, scope);
            }
        }

        private napi_value SpeechVoices(napi_env env, napi_callback_info info) => Js(env, () =>
            speech.SetVoices(ReadString(env, Arguments(env, info, 1)[0])));

        private napi_value SpeechCompleted(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            var args = Arguments(env, info, 3);
            speech.Complete(ReadInt(env, args[0]), ReadString(env, args[1]), ReadInt(env, args[2]) != 0);
        });

        private napi_value NotificationActivated(napi_env env, napi_callback_info info) => Js(env, () =>
            options?.Notifications.ReceiveActivation(ReadString(env, Arguments(env, info, 1)[0])));

        private napi_value InteractionCompleted(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            var args = Arguments(env, info, 3);
            interaction?.Complete(ReadInt(env, args[0]), ReadString(env, args[1]), ReadString(env, args[2]));
        });

        private napi_value LayoutFullScreenChanged(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            layoutFullScreen = ReadInt(env, Arguments(env, info, 1)[0]) != 0;
        });

        private napi_value SetActive(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            this.active = ReadInt(env, Arguments(env, info, 1)[0]) != 0;
            if (this.host != null)
            {
                this.host.InvokeOnRenderThread(() => this.host.SetActive(this.active));
            }
        });
        private napi_value SetSafeAreaInsets(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            napi_value[] args = Arguments(env, info, 6);
            var metrics = (Width: ReadInt(env, args[0]), Height: ReadInt(env, args[1]),
                Insets: new UI.Geometry.UiThickness(ReadInt(env, args[2]), ReadInt(env, args[3]), ReadInt(env, args[4]), ReadInt(env, args[5])));
            this.safeArea = metrics;
            this.host?.InvokeOnRenderThread(() => this.host.SetSafeAreaInsets(metrics.Width, metrics.Height, metrics.Insets));
        });

        private napi_value SetTextInputWindow(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            var args = Arguments(env, info, 3);
            var metrics = (Left: ReadInt(env, args[0]), Top: ReadInt(env, args[1]), KeyboardHeight: ReadInt(env, args[2]));
            this.textInputWindow = metrics;
            this.host?.TextInputHandler.SetWindowMetrics(metrics.Left, metrics.Top, metrics.KeyboardHeight);
        });

        private napi_value UpdateGravity(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            if (this.host == null) return;
            var args = Arguments(env, info, 6);
            double x = 0, y = 0, z = 0, timestamp = 0;
            Check(node_api.napi_get_value_double(env, args[0], &x));
            Check(node_api.napi_get_value_double(env, args[1], &y));
            Check(node_api.napi_get_value_double(env, args[2], &z));
            Check(node_api.napi_get_value_double(env, args[3], &timestamp));
            this.host?.UpdateGravity(new(-(float)x, -(float)y, -(float)z), timestamp * 1e-9,
                ReadInt(env, args[4]), ReadInt(env, args[5]) != 0);
        });

        private napi_value Key(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            napi_value[] args = Arguments(env, info, 2);
            this.host?.DispatchKeyboardInput(ReadInt(env, args[0]), ReadInt(env, args[1]) != 0);
        });
        private napi_value Wheel(napi_env env, napi_callback_info info) => Js(env, () =>
        {
            napi_value[] args = Arguments(env, info, 2, allowMissingLastArgument: true);
            double delta = 0, horizontal = 0;
            Check(node_api.napi_get_value_double(env, args[0], &delta));
            if (args.Length == 2) Check(node_api.napi_get_value_double(env, args[1], &horizontal));
            this.host?.DispatchMouseWheel(delta, horizontal);
        });
        private napi_value DisposeFromJs(napi_env env, napi_callback_info info) => Js(env, Stop);
        private void Cursor(CursorRequest cursor) => Send("cursor", new() { ["png"] = Convert.ToBase64String(cursor.Png.Span), ["width"] = cursor.Width, ["height"] = cursor.Height, ["x"] = cursor.HotSpotX, ["y"] = cursor.HotSpotY, ["type"] = (int)cursor.Type });
        private void Send(string command, JsonObject payload) => this.commands?.Send(command, payload.ToJsonString());
        private void Guard(Action action)
        {
            if (this.disposed || this.failed)
            {
                return;
            }

            try
            {
                this.loop.VerifyAccess();
                action();
            }
            catch (Exception error)
            {
                this.failed = true;
                Hilog.Error("WindEngine", error.ToString());
                Send("error", new() { ["message"] = error.Message });
            }
        }

        private napi_value Js(napi_env env, Action action)
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                byte[] text = Encoding.UTF8.GetBytes(error.Message + '\0');
                fixed (byte* pointer = text)
                    ModuleNative.napi_throw_error(env, null, (sbyte*)pointer);
            }

            napi_value result = default;
            _ = node_api.napi_get_undefined(env, &result);
            return result;
        }

        private void Stop()
        {
            if (this.disposed)
            {
                return;
            }

            this.loop.VerifyAccess();
            this.disposed = true;
            DisposalBatch cleanup = new();
            speech.CloseCatalog();
            cleanup.Dispose(this.accessibility);
            cleanup.Dispose(this.host);
            interaction?.Close();
            if (this.component != null)
            {
                cleanup.Run(() => _ = Ace.OH_NativeXComponent_UnregisterOnFrameCallback(this.component));
            }
            cleanup.Dispose(this.loop);
            cleanup.Dispose(this.loopWake);
            cleanup.Dispose(this.commands);
            if (this.systemLanguage.Pointer != 0)
            {
                cleanup.Run(() => Check(node_api.napi_delete_reference(this.environment, this.systemLanguage)));
                this.systemLanguage = default;
            }
            cleanup.ThrowIfFailed("OpenHarmony module cleanup failed.");
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Cleanup(void* data)
        {
            GCHandle handle = GCHandle.FromIntPtr((nint)data);
            OpenHarmonyModule module = (OpenHarmonyModule)handle.Target;
            try
            {
                module.Stop();
            }
            catch (Exception error)
            {
                Hilog.Error("WindEngine", error.ToString());
            }
            finally
            {
                NativeMemory.Free(module.surfaceCallbacks);
                NativeMemory.Free(module.mouseCallbacks);
                handle.Free();
            }
        }

        private static napi_value[] Arguments(napi_env env, napi_callback_info info, int count, bool allowMissingLastArgument = false)
        {
            napi_value[] values = new napi_value[count];
            nuint actual = (nuint)count;
            fixed (napi_value* pointer = values)
                Check(node_api.napi_get_cb_info(env, info, &actual, pointer, null, null));
            if (allowMissingLastArgument && actual == (nuint)(count - 1))
            {
                return values[..(int)actual];
            }

            if (actual != (nuint)count)
            {
                throw new ArgumentException($"Expected {count} arguments.");
            }

            return values;
        }

        private static int ReadInt(napi_env env, napi_value value)
        {
            int result = 0;
            Check(node_api.napi_get_value_int32(env, value, &result));
            return result;
        }

        private static string ReadString(napi_env env, napi_value value)
        {
            nuint length = 0;
            Check(node_api.napi_get_value_string_utf8(env, value, null, 0, &length));
            byte[] data = new byte[checked((int)length + 1)];
            fixed (byte* pointer = data)
                Check(node_api.napi_get_value_string_utf8(env, value, (sbyte*)pointer, (nuint)data.Length, &length));
            return Encoding.UTF8.GetString(data, 0, (int)length);
        }

        internal static void Check(napi_status result)
        {
            if (result != napi_status.napi_ok)
            {
                throw new InvalidOperationException($"N-API error: {result}.");
            }
        }

        private static void Check(int result)
        {
            if (result != 0)
            {
                throw new InvalidOperationException($"XComponent error: {result}.");
            }
        }
    }

    internal static unsafe partial class ModuleNative
    {
        [LibraryImport("libace_napi.z.so")]
        internal static partial napi_status napi_add_env_cleanup_hook(napi_env env, delegate* unmanaged[Cdecl]<void*, void> callback, void* data);
        [LibraryImport("libace_napi.z.so")]
        internal static partial napi_status napi_throw_error(napi_env env, sbyte* code, sbyte* message);
        [LibraryImport("libace_napi.z.so")]
        internal static partial napi_status napi_open_handle_scope(napi_env env, nint* result);
        [LibraryImport("libace_napi.z.so")]
        internal static partial napi_status napi_close_handle_scope(napi_env env, nint scope);
        [LibraryImport("libace_napi.z.so")]
        internal static partial napi_status napi_get_and_clear_last_exception(napi_env env, napi_value* result);
    }
}
