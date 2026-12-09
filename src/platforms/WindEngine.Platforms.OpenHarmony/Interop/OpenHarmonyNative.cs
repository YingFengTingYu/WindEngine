using System;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
#pragma warning disable CS0649
    internal readonly struct napi_value
    {
        public readonly nint Pointer;
    }

    internal readonly struct napi_env
    {
        public readonly nint Pointer;
    }

    internal readonly struct napi_callback_info
    {
        public readonly nint Pointer;
    }

    internal readonly struct napi_ref
    {
        public readonly nint Pointer;
    }

    internal readonly struct napi_threadsafe_function
    {
        public readonly nint Pointer;
    }

    internal enum napi_threadsafe_function_release_mode
    {
        napi_tsfn_release,
        napi_tsfn_abort
    }

    internal enum napi_threadsafe_function_call_mode
    {
        napi_tsfn_nonblocking,
        napi_tsfn_blocking
    }

    internal enum napi_status
    {
        napi_ok,
        napi_invalid_arg,
        napi_object_expected,
        napi_string_expected,
        napi_name_expected,
        napi_function_expected,
        napi_number_expected,
        napi_boolean_expected,
        napi_array_expected,
        napi_generic_failure,
        napi_pending_exception,
        napi_cancelled,
        napi_escape_called_twice,
        napi_handle_scope_mismatch,
        napi_callback_scope_mismatch,
        napi_queue_full,
        napi_closing,
        napi_bigint_expected,
        napi_date_expected,
        napi_arraybuffer_expected,
        napi_detachable_arraybuffer_expected,
        napi_would_deadlock,
        napi_create_ark_runtime_too_many_envs = 22,
        napi_create_ark_runtime_only_one_env_per_thread = 23,
        napi_destroy_ark_runtime_env_not_exist = 24
    }

    internal unsafe struct napi_module
    {
        public int nm_version;
        public uint nm_flags;
        public sbyte* nm_filename;
        public delegate* unmanaged[Cdecl]<napi_env, napi_value, napi_value> napi_addon_register_func;
        public sbyte* nm_modname;
        public void* nm_priv;
        public void* reserved_0;
        public void* reserved_1;
        public void* reserved_2;
        public void* reserved_3;
    }

    internal enum LogType
    {
        LOG_APP = 0
    }

    internal enum LogLevel
    {
        LOG_DEBUG = 3,
        LOG_INFO = 4,
        LOG_WARN = 5,
        LOG_ERROR = 6,
        LOG_FATAL = 7
    }

    internal enum OH_NATIVEXCOMPONENT_RESULT
    {
        SUCCESS = 0,
        FAILED = -1,
        BAD_PARAMETER = -2
    }

    internal enum OH_NativeXComponent_TouchEventType
    {
        OH_NATIVEXCOMPONENT_DOWN = 0,
        OH_NATIVEXCOMPONENT_UP,
        OH_NATIVEXCOMPONENT_MOVE,
        OH_NATIVEXCOMPONENT_CANCEL,
        OH_NATIVEXCOMPONENT_UNKNOWN
    }

    internal enum OH_NativeXComponent_TouchPointToolType
    {
        Unknown = 0,
        Finger,
        Pen,
        Rubber,
        Brush,
        Pencil,
        Airbrush,
        Mouse,
        Lens
    }

    internal enum OH_NativeXComponent_EventSourceType
    {
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_UNKNOWN = 0,
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_MOUSE,
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_TOUCHSCREEN,
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_TOUCHPAD,
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_JOYSTICK,
        OH_NATIVEXCOMPONENT_SOURCE_TYPE_KEYBOARD
    }

    internal enum OH_NativeXComponent_MouseEventAction
    {
        OH_NATIVEXCOMPONENT_MOUSE_NONE = 0,
        OH_NATIVEXCOMPONENT_MOUSE_PRESS,
        OH_NATIVEXCOMPONENT_MOUSE_RELEASE,
        OH_NATIVEXCOMPONENT_MOUSE_MOVE,
        OH_NATIVEXCOMPONENT_MOUSE_CANCEL
    }

    [Flags]
    internal enum OH_NativeXComponent_MouseEventButton
    {
        OH_NATIVEXCOMPONENT_NONE_BUTTON = 0,
        OH_NATIVEXCOMPONENT_LEFT_BUTTON = 0x01,
        OH_NATIVEXCOMPONENT_RIGHT_BUTTON = 0x02,
        OH_NATIVEXCOMPONENT_MIDDLE_BUTTON = 0x04,
        OH_NATIVEXCOMPONENT_BACK_BUTTON = 0x08,
        OH_NATIVEXCOMPONENT_FORWARD_BUTTON = 0x10
    }

    internal enum OH_NativeXComponent_KeyAction
    {
        OH_NATIVEXCOMPONENT_KEY_ACTION_UNKNOWN = -1,
        OH_NATIVEXCOMPONENT_KEY_ACTION_DOWN = 0,
        OH_NATIVEXCOMPONENT_KEY_ACTION_UP
    }

    internal struct OH_NativeXComponent
    {
    }

    internal struct OH_NativeXComponent_KeyEvent
    {
    }

    internal struct InputMethod_TextEditorProxy
    {
    }

    internal struct InputMethod_InputMethodProxy
    {
    }

    internal struct InputMethod_AttachOptions
    {
    }

    internal struct InputMethod_TextConfig
    {
    }

    internal struct InputMethod_CursorInfo
    {
    }

    internal struct InputMethod_PrivateCommand
    {
    }

    internal struct OH_Pasteboard
    {
    }

    internal struct OH_UdmfData
    {
    }

    internal struct OH_UdmfRecord
    {
    }

    internal struct OH_UdsPlainText
    {
    }

    internal enum InputMethod_KeyboardStatus
    {
        IME_KEYBOARD_STATUS_NONE = 0,
        IME_KEYBOARD_STATUS_HIDE = 1,
        IME_KEYBOARD_STATUS_SHOW = 2
    }

    internal enum InputMethod_EnterKeyType
    {
        IME_ENTER_KEY_UNSPECIFIED = 0,
        IME_ENTER_KEY_NONE = 1,
        IME_ENTER_KEY_GO = 2,
        IME_ENTER_KEY_SEARCH = 3,
        IME_ENTER_KEY_SEND = 4,
        IME_ENTER_KEY_NEXT = 5,
        IME_ENTER_KEY_DONE = 6,
        IME_ENTER_KEY_PREVIOUS = 7,
        IME_ENTER_KEY_NEWLINE = 8
    }

    internal enum InputMethod_Direction
    {
        IME_DIRECTION_NONE = 0,
        IME_DIRECTION_UP = 1,
        IME_DIRECTION_DOWN = 2,
        IME_DIRECTION_LEFT = 3,
        IME_DIRECTION_RIGHT = 4
    }

    internal enum InputMethod_ExtendAction
    {
        IME_EXTEND_ACTION_SELECT_ALL = 0,
        IME_EXTEND_ACTION_CUT = 3,
        IME_EXTEND_ACTION_COPY = 4,
        IME_EXTEND_ACTION_PASTE = 5
    }

    internal enum InputMethod_TextInputType
    {
        IME_TEXT_INPUT_TYPE_NONE = -1,
        IME_TEXT_INPUT_TYPE_TEXT = 0,
        IME_TEXT_INPUT_TYPE_VISIBLE_PASSWORD = 7
    }

    internal enum InputMethod_ErrorCode
    {
        IME_ERR_OK = 0,
        IME_ERR_UNDEFINED = 1,
        IME_ERR_PARAMCHECK = 401,
        IME_ERR_IMCLIENT = 12800003,
        IME_ERR_IMMS = 12800008,
        IME_ERR_DETACHED = 12800009,
        IME_ERR_NULL_POINTER = 12802000
    }

    internal unsafe struct OH_NativeXComponent_Callback
    {
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> OnSurfaceCreated;
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> OnSurfaceChanged;
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> OnSurfaceDestroyed;
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> DispatchTouchEvent;
    }

    internal unsafe struct OH_NativeXComponent_MouseEvent_Callback
    {
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> DispatchMouseEvent;
        public delegate* unmanaged[Cdecl]<OH_NativeXComponent*, bool, void> DispatchHoverEvent;
    }

    internal struct OH_NativeXComponent_TouchPoint
    {
        public int id;
        public float screenX;
        public float screenY;
        public float x;
        public float y;
        public OH_NativeXComponent_TouchEventType type;
        public double size;
        public float force;
        public long timeStamp;
        public bool isPressed;
    }

    [System.Runtime.CompilerServices.InlineArray(10)]
    internal struct OH_NativeXComponent_TouchPoint_Array
    {
        private OH_NativeXComponent_TouchPoint element0;
    }

    internal struct OH_NativeXComponent_TouchEvent
    {
        public int id;
        public float screenX;
        public float screenY;
        public float x;
        public float y;
        public OH_NativeXComponent_TouchEventType type;
        public double size;
        public float force;
        public long deviceId;
        public long timeStamp;
        public OH_NativeXComponent_TouchPoint_Array touchPoints;
        public uint numPoints;
    }

    internal struct OH_NativeXComponent_MouseEvent
    {
        public float x;
        public float y;
        public float screenX;
        public float screenY;
        public long timestamp;
        public OH_NativeXComponent_MouseEventAction action;
        public OH_NativeXComponent_MouseEventButton button;
    }

    internal enum OH_AudioStream_Result
    {
        AUDIOSTREAM_SUCCESS = 0,
        AUDIOSTREAM_ERROR_INVALID_PARAM = 1,
        AUDIOSTREAM_ERROR_ILLEGAL_STATE = 2,
        AUDIOSTREAM_ERROR_SYSTEM = 3,
        AUDIOSTREAM_ERROR_UNSUPPORTED_FORMAT = 4
    }

    internal enum OH_AudioStream_State
    {
        AUDIOSTREAM_STATE_NEW = 0,
        AUDIOSTREAM_STATE_PREPARED,
        AUDIOSTREAM_STATE_RUNNING,
        AUDIOSTREAM_STATE_STOPPED,
        AUDIOSTREAM_STATE_RELEASED,
        AUDIOSTREAM_STATE_PAUSED
    }

    internal enum OH_AudioStream_Type
    {
        AUDIOSTREAM_TYPE_RENDERER = 1,
        AUDIOSTREAM_TYPE_CAPTURER = 2
    }

    internal enum OH_AudioStream_SampleFormat
    {
        AUDIOSTREAM_SAMPLE_U8 = 0,
        AUDIOSTREAM_SAMPLE_S16LE = 1,
        AUDIOSTREAM_SAMPLE_S24LE = 2,
        AUDIOSTREAM_SAMPLE_S32LE = 3,
        AUDIOSTREAM_SAMPLE_F32LE = 4
    }

    internal enum OH_AudioStream_EncodingType
    {
        AUDIOSTREAM_ENCODING_TYPE_RAW = 0,
        AUDIOSTREAM_ENCODING_TYPE_AUDIOVIVID = 1,
        AUDIOSTREAM_ENCODING_TYPE_E_AC3 = 2
    }

    internal enum OH_AudioStream_Usage
    {
        AUDIOSTREAM_USAGE_UNKNOWN = 0,
        AUDIOSTREAM_USAGE_MUSIC = 1,
        AUDIOSTREAM_USAGE_VOICE_COMMUNICATION = 2,
        AUDIOSTREAM_USAGE_VOICE_ASSISTANT = 3,
        AUDIOSTREAM_USAGE_ALARM = 4,
        AUDIOSTREAM_USAGE_VOICE_MESSAGE = 5,
        AUDIOSTREAM_USAGE_RINGTONE = 6,
        AUDIOSTREAM_USAGE_NOTIFICATION = 7,
        AUDIOSTREAM_USAGE_ACCESSIBILITY = 8,
        AUDIOSTREAM_USAGE_MOVIE = 10,
        AUDIOSTREAM_USAGE_GAME = 11,
        AUDIOSTREAM_USAGE_AUDIOBOOK = 12,
        AUDIOSTREAM_USAGE_NAVIGATION = 13,
        AUDIOSTREAM_USAGE_VIDEO_COMMUNICATION = 17
    }

    internal enum OH_AudioStream_LatencyMode
    {
        AUDIOSTREAM_LATENCY_MODE_NORMAL = 0,
        AUDIOSTREAM_LATENCY_MODE_FAST = 1
    }

    internal enum OH_AudioData_Callback_Result
    {
        AUDIO_DATA_CALLBACK_RESULT_INVALID = -1,
        AUDIO_DATA_CALLBACK_RESULT_VALID = 0
    }

    internal struct OH_AudioStreamBuilder
    {
    }

    internal struct OH_AudioRenderer
    {
    }

    internal static unsafe partial class node_api
    {
        [LibraryImport("libace_napi.z.so")]
        public static partial void napi_module_register(napi_module* module);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_named_property(napi_env env, napi_value obj, sbyte* utf8name, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_unwrap(napi_env env, napi_value jsObject, void** result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_function(napi_env env, sbyte* utf8name, nuint length, delegate* unmanaged[Cdecl]<napi_env, napi_callback_info, napi_value> cb, void* data, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_set_named_property(napi_env env, napi_value obj, sbyte* utf8name, napi_value value);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_cb_info(napi_env env, napi_callback_info cbinfo, nuint* argc, napi_value* argv, napi_value* thisArg, void** data);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_undefined(napi_env env, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_value_string_utf8(napi_env env, napi_value value, sbyte* buf, nuint bufsize, nuint* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_reference(napi_env env, napi_value value, uint initialRefcount, napi_ref* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_delete_reference(napi_env env, napi_ref reference);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_reference_value(napi_env env, napi_ref reference, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_call_function(napi_env env, napi_value recv, napi_value func, nuint argc, napi_value* argv, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_string_utf8(napi_env env, sbyte* str, nuint length, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_int32(napi_env env, int value, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_double(napi_env env, double value, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_arraybuffer(napi_env env, nuint byteLength, void** data, napi_value* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_create_threadsafe_function(napi_env env, napi_value func, napi_value asyncResource, napi_value asyncResourceName, nuint maxQueueSize, nuint initialThreadCount, void* threadFinalizeData, delegate* unmanaged[Cdecl]<napi_env, void*, void*, void> threadFinalizeCallback, void* context, delegate* unmanaged[Cdecl]<napi_env, napi_value, void*, void*, void> callJsCallback, napi_threadsafe_function* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_call_threadsafe_function(napi_threadsafe_function function, void* data, napi_threadsafe_function_call_mode mode);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_release_threadsafe_function(napi_threadsafe_function function, napi_threadsafe_function_release_mode mode);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_value_int32(napi_env env, napi_value value, int* result);
        [LibraryImport("libace_napi.z.so")]
        public static partial napi_status napi_get_value_double(napi_env env, napi_value value, double* result);
        public static bool TryGetInt32(napi_env env, napi_value value, out int result)
        {
            int valueResult = 0;
            if (napi_get_value_int32(env, value, &valueResult) != napi_status.napi_ok)
            {
                result = 0;
                return false;
            }

            result = valueResult;
            return true;
        }

        public static bool TryGetDouble(napi_env env, napi_value value, out double result)
        {
            double valueResult = 0;
            if (napi_get_value_double(env, value, &valueResult) != napi_status.napi_ok)
            {
                result = 0;
                return false;
            }

            result = valueResult;
            return true;
        }

        public static bool TryGetStringUtf8(napi_env env, napi_value value, out string result)
        {
            result = null;
            nuint length = 0;
            if (napi_get_value_string_utf8(env, value, null, 0, &length) != napi_status.napi_ok)
            {
                return false;
            }

            byte[] buffer = new byte[checked((int)length + 1)];
            fixed (byte* bufferPtr = buffer)
            {
                if (napi_get_value_string_utf8(env, value, (sbyte*)bufferPtr, (nuint)buffer.Length, &length) != napi_status.napi_ok)
                {
                    return false;
                }

                result = Marshal.PtrToStringUTF8((nint)bufferPtr, checked((int)length));
                return true;
            }
        }
    }

    internal static unsafe partial class Ace
    {
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetXComponentSize(OH_NativeXComponent* component, void* window, ulong* width, ulong* height);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetTouchEvent(OH_NativeXComponent* component, void* window, OH_NativeXComponent_TouchEvent* touchEvent);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetTouchEventSourceType(OH_NativeXComponent* component, int pointId, OH_NativeXComponent_EventSourceType* sourceType);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetTouchPointToolType(OH_NativeXComponent* component, uint pointIndex, OH_NativeXComponent_TouchPointToolType* toolType);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetMouseEvent(OH_NativeXComponent* component, void* window, OH_NativeXComponent_MouseEvent* mouseEvent);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_RegisterCallback(OH_NativeXComponent* component, OH_NativeXComponent_Callback* callback);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_RegisterMouseEventCallback(OH_NativeXComponent* component, OH_NativeXComponent_MouseEvent_Callback* callback);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_RegisterKeyEventCallback(OH_NativeXComponent* component, delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> callback);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_RegisterBlurEventCallback(OH_NativeXComponent* component, delegate* unmanaged[Cdecl]<OH_NativeXComponent*, void*, void> callback);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetKeyEvent(OH_NativeXComponent* component, OH_NativeXComponent_KeyEvent** keyEvent);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetKeyEventAction(OH_NativeXComponent_KeyEvent* keyEvent, OH_NativeXComponent_KeyAction* action);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_GetKeyEventCode(OH_NativeXComponent_KeyEvent* keyEvent, int* code);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_RegisterOnFrameCallback(OH_NativeXComponent* component, delegate* unmanaged[Cdecl]<OH_NativeXComponent*, ulong, ulong, void> callback);
        [LibraryImport("libace_ndk.z.so")]
        public static partial int OH_NativeXComponent_UnregisterOnFrameCallback(OH_NativeXComponent* component);
    }

    internal static unsafe partial class OHInputMethod
    {
        private const string LibraryName = "libohinputmethod.so";
        [LibraryImport(LibraryName)]
        public static partial InputMethod_TextEditorProxy* OH_TextEditorProxy_Create();
        [LibraryImport(LibraryName)]
        public static partial void OH_TextEditorProxy_Destroy(InputMethod_TextEditorProxy* proxy);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetGetTextConfigFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_TextConfig*, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetInsertTextFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, char*, nuint, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetDeleteForwardFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetDeleteBackwardFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetSendKeyboardStatusFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_KeyboardStatus, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetSendEnterKeyFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_EnterKeyType, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetMoveCursorFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_Direction, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetHandleSetSelectionFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, int, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetHandleExtendActionFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_ExtendAction, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetGetLeftTextOfCursorFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, char*, nuint*, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetGetRightTextOfCursorFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, char*, nuint*, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetGetTextIndexAtCursorFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetReceivePrivateCommandFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_PrivateCommand**, nuint, int> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetSetPreviewTextFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, char*, nuint, int, int, int> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextEditorProxy_SetFinishTextPreviewFunc(InputMethod_TextEditorProxy* proxy, delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, void> callback);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_AttachOptions* OH_AttachOptions_Create(byte showKeyboard);
        [LibraryImport(LibraryName)]
        public static partial void OH_AttachOptions_Destroy(InputMethod_AttachOptions* options);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodController_Attach(InputMethod_TextEditorProxy* textEditorProxy, InputMethod_AttachOptions* options, InputMethod_InputMethodProxy** inputMethodProxy);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodController_Detach(InputMethod_InputMethodProxy* inputMethodProxy);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodProxy_ShowKeyboard(InputMethod_InputMethodProxy* inputMethodProxy);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodProxy_NotifySelectionChange(InputMethod_InputMethodProxy* inputMethodProxy, char* text, nuint length, int start, int end);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodProxy_NotifyConfigurationChange(InputMethod_InputMethodProxy* inputMethodProxy, InputMethod_EnterKeyType enterKey, InputMethod_TextInputType textType);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_InputMethodProxy_NotifyCursorUpdate(InputMethod_InputMethodProxy* inputMethodProxy, InputMethod_CursorInfo* cursorInfo);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_CursorInfo* OH_CursorInfo_Create(double left, double top, double width, double height);
        [LibraryImport(LibraryName)]
        public static partial void OH_CursorInfo_Destroy(InputMethod_CursorInfo* cursorInfo);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_CursorInfo_SetRect(InputMethod_CursorInfo* cursorInfo, double left, double top, double width, double height);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_GetCursorInfo(InputMethod_TextConfig* config, InputMethod_CursorInfo** cursorInfo);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_SetInputType(InputMethod_TextConfig* config, InputMethod_TextInputType inputType);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_SetEnterKeyType(InputMethod_TextConfig* config, InputMethod_EnterKeyType enterKeyType);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_SetPreviewTextSupport(InputMethod_TextConfig* config, byte supported);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_SetSelection(InputMethod_TextConfig* config, int start, int end);
        [LibraryImport(LibraryName)]
        public static partial InputMethod_ErrorCode OH_TextConfig_SetWindowId(InputMethod_TextConfig* config, int windowId);
    }

    internal static unsafe partial class OHPasteboard
    {
        private const string LibraryName = "libpasteboard.so";
        [LibraryImport(LibraryName)]
        public static partial OH_Pasteboard* OH_Pasteboard_Create();
        [LibraryImport(LibraryName)]
        public static partial void OH_Pasteboard_Destroy(OH_Pasteboard* pasteboard);
        [LibraryImport(LibraryName)]
        public static partial OH_UdmfData* OH_Pasteboard_GetData(OH_Pasteboard* pasteboard, int* status);
        [LibraryImport(LibraryName)]
        public static partial int OH_Pasteboard_SetData(OH_Pasteboard* pasteboard, OH_UdmfData* data);
    }

    internal static unsafe partial class OHUdmf
    {
        private const string LibraryName = "libudmf.so";
        [LibraryImport(LibraryName)]
        public static partial OH_UdmfData* OH_UdmfData_Create();
        [LibraryImport(LibraryName)]
        public static partial void OH_UdmfData_Destroy(OH_UdmfData* data);
        [LibraryImport(LibraryName)]
        public static partial int OH_UdmfData_AddRecord(OH_UdmfData* data, OH_UdmfRecord* record);
        [LibraryImport(LibraryName)]
        public static partial OH_UdmfRecord** OH_UdmfData_GetRecords(OH_UdmfData* data, uint* count);
        [LibraryImport(LibraryName)]
        public static partial OH_UdmfRecord* OH_UdmfRecord_Create();
        [LibraryImport(LibraryName)]
        public static partial void OH_UdmfRecord_Destroy(OH_UdmfRecord* record);
        [LibraryImport(LibraryName)]
        public static partial int OH_UdmfRecord_AddPlainText(OH_UdmfRecord* record, OH_UdsPlainText* plainText);
        [LibraryImport(LibraryName)]
        public static partial int OH_UdmfRecord_GetPlainText(OH_UdmfRecord* record, OH_UdsPlainText* plainText);
        [LibraryImport(LibraryName)]
        public static partial OH_UdsPlainText* OH_UdsPlainText_Create();
        [LibraryImport(LibraryName)]
        public static partial void OH_UdsPlainText_Destroy(OH_UdsPlainText* plainText);
        [LibraryImport(LibraryName)]
        public static partial int OH_UdsPlainText_SetContent(OH_UdsPlainText* plainText, sbyte* content);
        [LibraryImport(LibraryName)]
        public static partial sbyte* OH_UdsPlainText_GetContent(OH_UdsPlainText* plainText);
    }

    internal static unsafe partial class Hilog
    {
        [LibraryImport("libhilog.so")]
        private static partial int HiLogPrint(LogType type, LogLevel level, uint domain, sbyte* tag, sbyte* message);
        public static void Debug(string tag, string message)
        {
            _ = Print(LogLevel.LOG_DEBUG, tag, message);
        }

        public static void Info(string tag, string message)
        {
            _ = Print(LogLevel.LOG_INFO, tag, message);
        }

        public static void Warn(string tag, string message)
        {
            _ = Print(LogLevel.LOG_WARN, tag, message);
        }

        public static void Error(string tag, string message)
        {
            _ = Print(LogLevel.LOG_ERROR, tag, message);
        }

        private static int Print(LogLevel level, string tag, string message)
        {
            nint tagPtr = Marshal.StringToHGlobalAnsi(tag);
            nint messagePtr = Marshal.StringToHGlobalAnsi(message);
            try
            {
                return HiLogPrint(LogType.LOG_APP, level, 0, (sbyte*)tagPtr, (sbyte*)messagePtr);
            }
            finally
            {
                Marshal.FreeHGlobal(tagPtr);
                Marshal.FreeHGlobal(messagePtr);
            }
        }
    }

    internal static unsafe partial class OHAudio
    {
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_Create(OH_AudioStreamBuilder** builder, OH_AudioStream_Type type);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_Destroy(OH_AudioStreamBuilder* builder);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetSamplingRate(OH_AudioStreamBuilder* builder, int rate);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetChannelCount(OH_AudioStreamBuilder* builder, int channelCount);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetSampleFormat(OH_AudioStreamBuilder* builder, OH_AudioStream_SampleFormat format);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetEncodingType(OH_AudioStreamBuilder* builder, OH_AudioStream_EncodingType encodingType);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetLatencyMode(OH_AudioStreamBuilder* builder, OH_AudioStream_LatencyMode latencyMode);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererInfo(OH_AudioStreamBuilder* builder, OH_AudioStream_Usage usage);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetFrameSizeInCallback(OH_AudioStreamBuilder* builder, int frameSize);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_SetRendererWriteDataCallback(OH_AudioStreamBuilder* builder, delegate* unmanaged[Cdecl]<OH_AudioRenderer*, void*, void*, int, OH_AudioData_Callback_Result> callback, void* userData);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioStreamBuilder_GenerateRenderer(OH_AudioStreamBuilder* builder, OH_AudioRenderer** audioRenderer);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioRenderer_Start(OH_AudioRenderer* renderer);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioRenderer_Pause(OH_AudioRenderer* renderer);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioRenderer_GetCurrentState(OH_AudioRenderer* renderer, OH_AudioStream_State* state);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioRenderer_Stop(OH_AudioRenderer* renderer);
        [LibraryImport("libohaudio.so")]
        public static partial OH_AudioStream_Result OH_AudioRenderer_Release(OH_AudioRenderer* renderer);
    }

    internal struct NativeResourceManager
    {
    }

    internal struct RawFile64
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RawFileDescriptor64
    {
        public int Fd;
        public long Start;
        public long Length;
    }

    internal static unsafe partial class RawFile
    {
        [LibraryImport("librawfile.z.so")]
        public static partial NativeResourceManager* OH_ResourceManager_InitNativeResourceManager(napi_env env, napi_value jsResMgr);
        [LibraryImport("librawfile.z.so")]
        public static partial void OH_ResourceManager_ReleaseNativeResourceManager(NativeResourceManager* resMgr);
        [LibraryImport("librawfile.z.so")]
        public static partial RawFile64* OH_ResourceManager_OpenRawFile64(NativeResourceManager* mgr, sbyte* fileName);
        [LibraryImport("librawfile.z.so")]
        public static partial long OH_ResourceManager_ReadRawFile64(RawFile64* rawFile, void* buffer, long length);
        [LibraryImport("librawfile.z.so")]
        public static partial long OH_ResourceManager_GetRawFileSize64(RawFile64* rawFile);
        [LibraryImport("librawfile.z.so")]
        public static partial void OH_ResourceManager_CloseRawFile64(RawFile64* rawFile);
        [LibraryImport("librawfile.z.so")]
        [return: MarshalAs(UnmanagedType.I1)]
        public static partial bool OH_ResourceManager_GetRawFileDescriptor64(RawFile64* rawFile, RawFileDescriptor64* descriptor);
        [LibraryImport("librawfile.z.so")]
        [return: MarshalAs(UnmanagedType.I1)]
        public static partial bool OH_ResourceManager_ReleaseRawFileDescriptor64(RawFileDescriptor64* descriptor);
        [LibraryImport("libc.so", EntryPoint = "dup", SetLastError = true)]
        public static partial int DuplicateFileDescriptor(int fd);
    }
}
#pragma warning restore CS0649
