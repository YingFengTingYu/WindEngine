using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony
{
    internal unsafe sealed class OpenHarmonyInputMethod : IDisposable
    {
        private const int KeyCodeUp = 2012;
        private const int KeyCodeDown = 2013;
        private const int KeyCodeLeft = 2014;
        private const int KeyCodeRight = 2015;
        private const int KeyCodeEnter = 2054;
        private const int KeyCodeBackspace = 2055;
        private const int KeyCodeDelete = 2071;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GetTextConfigCallback(InputMethod_TextEditorProxy* proxy, InputMethod_TextConfig* config);
        private readonly GetTextConfigCallback getTextConfigCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void InsertTextCallback(InputMethod_TextEditorProxy* proxy, char* text, nuint length);
        private readonly InsertTextCallback insertTextCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void DeleteForwardCallback(InputMethod_TextEditorProxy* proxy, int length);
        private readonly DeleteForwardCallback deleteForwardCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void DeleteBackwardCallback(InputMethod_TextEditorProxy* proxy, int length);
        private readonly DeleteBackwardCallback deleteBackwardCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SendKeyboardStatusCallback(InputMethod_TextEditorProxy* proxy, InputMethod_KeyboardStatus keyboardStatus);
        private readonly SendKeyboardStatusCallback sendKeyboardStatusCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SendEnterKeyCallback(InputMethod_TextEditorProxy* proxy, InputMethod_EnterKeyType enterKeyType);
        private readonly SendEnterKeyCallback sendEnterKeyCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void MoveCursorCallback(InputMethod_TextEditorProxy* proxy, InputMethod_Direction direction);
        private readonly MoveCursorCallback moveCursorCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetSelectionCallback(InputMethod_TextEditorProxy* proxy, int start, int end);
        private readonly SetSelectionCallback setSelectionCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void HandleExtendActionCallback(InputMethod_TextEditorProxy* proxy, InputMethod_ExtendAction action);
        private readonly HandleExtendActionCallback handleExtendActionCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GetLeftTextOfCursorCallback(InputMethod_TextEditorProxy* proxy, int number, char* text, nuint* length);
        private readonly GetLeftTextOfCursorCallback getLeftTextOfCursorCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void GetRightTextOfCursorCallback(InputMethod_TextEditorProxy* proxy, int number, char* text, nuint* length);
        private readonly GetRightTextOfCursorCallback getRightTextOfCursorCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetTextIndexAtCursorCallback(InputMethod_TextEditorProxy* proxy);
        private readonly GetTextIndexAtCursorCallback getTextIndexAtCursorCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ReceivePrivateCommandCallback(InputMethod_TextEditorProxy* proxy, InputMethod_PrivateCommand** privateCommand, nuint size);
        private readonly ReceivePrivateCommandCallback receivePrivateCommandCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetPreviewTextCallback(InputMethod_TextEditorProxy* proxy, char* text, nuint length, int start, int end);
        private readonly SetPreviewTextCallback setPreviewTextCallback;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FinishTextPreviewCallback(InputMethod_TextEditorProxy* proxy);
        private readonly FinishTextPreviewCallback finishTextPreviewCallback;
        private readonly OpenHarmonyHost app;
        private InputMethod_TextEditorProxy* textEditorProxy;
        private InputMethod_InputMethodProxy* inputMethodProxy;
        private InputMethod_AttachOptions* attachOptions;
        private bool disposed;
        public OpenHarmonyInputMethod(OpenHarmonyHost app)
        {
            getTextConfigCallback = GetTextConfig;
            insertTextCallback = InsertText;
            deleteForwardCallback = DeleteForward;
            deleteBackwardCallback = DeleteBackward;
            sendKeyboardStatusCallback = SendKeyboardStatus;
            sendEnterKeyCallback = SendEnterKey;
            moveCursorCallback = MoveCursor;
            setSelectionCallback = SetSelection;
            handleExtendActionCallback = HandleExtendAction;
            getLeftTextOfCursorCallback = GetLeftTextOfCursor;
            getRightTextOfCursorCallback = GetRightTextOfCursor;
            getTextIndexAtCursorCallback = GetTextIndexAtCursor;
            receivePrivateCommandCallback = ReceivePrivateCommand;
            setPreviewTextCallback = SetPreviewText;
            finishTextPreviewCallback = FinishTextPreview;
            this.app = app ?? throw new ArgumentNullException(nameof(app));
            textEditorProxy = OHInputMethod.OH_TextEditorProxy_Create();
            if (textEditorProxy == null)
            {
                throw new InvalidOperationException("Failed to create the OpenHarmony text editor proxy.");
            }

            try
            {
                RegisterCallbacks();
            }
            catch
            {
                OHInputMethod.OH_TextEditorProxy_Destroy(textEditorProxy);
                textEditorProxy = null;
                throw;
            }
        }

        public bool Attach()
        {
            if (disposed)
            {
                return false;
            }

            if (inputMethodProxy != null)
            {
                InputMethod_ErrorCode showResult = OHInputMethod.OH_InputMethodProxy_ShowKeyboard(inputMethodProxy);
                if (showResult == InputMethod_ErrorCode.IME_ERR_OK)
                {
                    return true;
                }

                Detach();
            }

            attachOptions = OHInputMethod.OH_AttachOptions_Create(1);
            if (attachOptions == null)
            {
                Hilog.Error("WindEngine", "Failed to create OpenHarmony input method attach options.");
                return false;
            }

            InputMethod_InputMethodProxy* newProxy = null;
            InputMethod_ErrorCode result = OHInputMethod.OH_InputMethodController_Attach(textEditorProxy, attachOptions, &newProxy);
            if (result != InputMethod_ErrorCode.IME_ERR_OK || newProxy == null)
            {
                Hilog.Error("WindEngine", $"OH_InputMethodController_Attach failed: {(int)result}");
                ReleaseAttachOptions();
                return false;
            }

            inputMethodProxy = newProxy;
            RefreshTextState();
            return true;
        }

        public void RefreshTextState()
        {
            if (disposed || inputMethodProxy == null)
            {
                return;
            }

            WindEngine.TextInputState state = app.TextInputHandler.GetState();
            fixed (char* text = state.Text)
            {
                InputMethod_ErrorCode result = OHInputMethod.OH_InputMethodProxy_NotifySelectionChange(inputMethodProxy, text, (nuint)state.Text.Length, state.SelectionAnchor, state.SelectionCaret);
                if (result != InputMethod_ErrorCode.IME_ERR_OK)
                {
                    Hilog.Warn("WindEngine", $"Failed to update OpenHarmony IME selection: {(int)result}");
                }
            }
        }

        public void Detach()
        {
            if (inputMethodProxy != null)
            {
                InputMethod_ErrorCode result = OHInputMethod.OH_InputMethodController_Detach(inputMethodProxy);
                if (result != InputMethod_ErrorCode.IME_ERR_OK && result != InputMethod_ErrorCode.IME_ERR_DETACHED)
                {
                    Hilog.Error("WindEngine", $"OH_InputMethodController_Detach failed: {(int)result}");
                }

                inputMethodProxy = null;
            }

            ReleaseAttachOptions();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            Detach();
            if (textEditorProxy != null)
            {
                OHInputMethod.OH_TextEditorProxy_Destroy(textEditorProxy);
                textEditorProxy = null;
            }
        }

        private void RegisterCallbacks()
        {
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetGetTextConfigFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_TextConfig*, void>)Marshal.GetFunctionPointerForDelegate(getTextConfigCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetGetTextConfigFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetInsertTextFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, char*, nuint, void>)Marshal.GetFunctionPointerForDelegate(insertTextCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetInsertTextFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetDeleteForwardFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, void>)Marshal.GetFunctionPointerForDelegate(deleteForwardCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetDeleteForwardFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetDeleteBackwardFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, void>)Marshal.GetFunctionPointerForDelegate(deleteBackwardCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetDeleteBackwardFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetSendKeyboardStatusFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_KeyboardStatus, void>)Marshal.GetFunctionPointerForDelegate(sendKeyboardStatusCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetSendKeyboardStatusFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetSendEnterKeyFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_EnterKeyType, void>)Marshal.GetFunctionPointerForDelegate(sendEnterKeyCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetSendEnterKeyFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetMoveCursorFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_Direction, void>)Marshal.GetFunctionPointerForDelegate(moveCursorCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetMoveCursorFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetHandleSetSelectionFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, int, void>)Marshal.GetFunctionPointerForDelegate(setSelectionCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetHandleSetSelectionFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetHandleExtendActionFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_ExtendAction, void>)Marshal.GetFunctionPointerForDelegate(handleExtendActionCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetHandleExtendActionFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetGetLeftTextOfCursorFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, char*, nuint*, void>)Marshal.GetFunctionPointerForDelegate(getLeftTextOfCursorCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetGetLeftTextOfCursorFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetGetRightTextOfCursorFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int, char*, nuint*, void>)Marshal.GetFunctionPointerForDelegate(getRightTextOfCursorCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetGetRightTextOfCursorFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetGetTextIndexAtCursorFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, int>)Marshal.GetFunctionPointerForDelegate(getTextIndexAtCursorCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetGetTextIndexAtCursorFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetReceivePrivateCommandFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, InputMethod_PrivateCommand**, nuint, int>)Marshal.GetFunctionPointerForDelegate(receivePrivateCommandCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetReceivePrivateCommandFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetSetPreviewTextFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, char*, nuint, int, int, int>)Marshal.GetFunctionPointerForDelegate(setPreviewTextCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetSetPreviewTextFunc));
            RegisterCallback(OHInputMethod.OH_TextEditorProxy_SetFinishTextPreviewFunc(textEditorProxy, (delegate* unmanaged[Cdecl]<InputMethod_TextEditorProxy*, void>)Marshal.GetFunctionPointerForDelegate(finishTextPreviewCallback)), nameof(OHInputMethod.OH_TextEditorProxy_SetFinishTextPreviewFunc));
        }

        private static void RegisterCallback(InputMethod_ErrorCode result, string callbackName)
        {
            if (result != InputMethod_ErrorCode.IME_ERR_OK)
            {
                throw new InvalidOperationException($"{callbackName} failed: {(int)result}");
            }
        }

        private void ReleaseAttachOptions()
        {
            if (attachOptions == null)
            {
                return;
            }

            OHInputMethod.OH_AttachOptions_Destroy(attachOptions);
            attachOptions = null;
        }

        private OpenHarmonyInputMethod GetActiveInputMethod(InputMethod_TextEditorProxy* proxy) => !disposed && proxy == textEditorProxy ? this : null;
        private void DispatchKey(int keyCode, int repeatCount = 1)
        {
            if (repeatCount <= 0)
            {
                return;
            }

            int count = Math.Min(repeatCount, 64);
            for (int i = 0; i < count; i++)
            {
                app.DispatchKeyboardInput(keyCode, true);
                app.DispatchKeyboardInput(keyCode, false);
            }
        }

        private WindEngine.TextInputState ApplyEdit(WindEngine.TextInputEdit edit)
        {
            WindEngine.TextInputState acceptedState = app.TextInputHandler.ApplyNativeEdit(edit);
            RefreshTextState();
            return acceptedState;
        }

        private WindEngine.TextInputState ReplaceSelection(string replacementText)
        {
            WindEngine.TextInputState state = app.TextInputHandler.GetState();
            return ReplaceRange(state.SelectionStart, state.SelectionEnd, replacementText);
        }

        private WindEngine.TextInputState ReplaceRange(int start, int end, string replacementText)
        {
            WindEngine.TextInputState state = app.TextInputHandler.GetState();
            int normalizedStart = Math.Clamp(Math.Min(start, end), 0, state.Text.Length);
            int normalizedEnd = Math.Clamp(Math.Max(start, end), normalizedStart, state.Text.Length);
            string replacement = replacementText ?? string.Empty;
            int caret = normalizedStart + replacement.Length;
            return ApplyEdit(WindEngine.TextInputEdit.ReplaceRange(normalizedStart, normalizedEnd, replacement, caret, caret));
        }

        private void DeleteText(bool backward, int length)
        {
            if (length <= 0)
            {
                return;
            }

            WindEngine.TextInputState state = app.TextInputHandler.GetState();
            if (state.SelectionStart != state.SelectionEnd)
            {
                ReplaceRange(state.SelectionStart, state.SelectionEnd, string.Empty);
                return;
            }

            int start = backward ? Math.Max(0, state.SelectionCaret - length) : state.SelectionCaret;
            int end = backward ? state.SelectionCaret : Math.Min(state.Text.Length, state.SelectionCaret + length);
            start = WindEngine.TextInputState.NormalizeUtf16Index(state.Text, start);
            if (!backward && end > 0 && end < state.Text.Length && char.IsHighSurrogate(state.Text[end - 1]) && char.IsLowSurrogate(state.Text[end]))
            {
                end++;
            }

            ReplaceRange(start, end, string.Empty);
        }

        private void SetSelectionRange(int anchor, int caret)
        {
            ApplyEdit(WindEngine.TextInputEdit.SetSelection(anchor, caret));
        }

        private void HandleEditAction(InputMethod_ExtendAction action)
        {
            WindEngine.TextInputState state = app.TextInputHandler.GetState();
            switch (action)
            {
                case InputMethod_ExtendAction.IME_EXTEND_ACTION_SELECT_ALL:
                    SetSelectionRange(0, state.Text.Length);
                    break;
                case InputMethod_ExtendAction.IME_EXTEND_ACTION_COPY:
                    if (state.SelectionStart != state.SelectionEnd)
                    {
                        app.TextInputHandler.SetClipboardText(state.Text.Substring(state.SelectionStart, state.SelectionEnd - state.SelectionStart));
                    }

                    break;
                case InputMethod_ExtendAction.IME_EXTEND_ACTION_CUT:
                    if (state.SelectionStart != state.SelectionEnd)
                    {
                        app.TextInputHandler.SetClipboardText(state.Text.Substring(state.SelectionStart, state.SelectionEnd - state.SelectionStart));
                        ReplaceRange(state.SelectionStart, state.SelectionEnd, string.Empty);
                    }

                    break;
                case InputMethod_ExtendAction.IME_EXTEND_ACTION_PASTE:
                    ReplaceSelection(app.TextInputHandler.GetClipboardText());
                    break;
            }
        }

        private static void CopyTextToBuffer(string value, char* text, nuint* length)
        {
            if (length == null)
            {
                return;
            }

            int copiedLength = value?.Length ?? 0;
            if (text != null && copiedLength > 0)
            {
                value.AsSpan().CopyTo(new Span<char>(text, copiedLength));
            }

            *length = (nuint)copiedLength;
        }

        private void GetTextConfig(InputMethod_TextEditorProxy* proxy, InputMethod_TextConfig* config)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                if (inputMethod == null || config == null)
                {
                    return;
                }

                _ = OHInputMethod.OH_TextConfig_SetInputType(config, InputMethod_TextInputType.IME_TEXT_INPUT_TYPE_TEXT);
                _ = OHInputMethod.OH_TextConfig_SetPreviewTextSupport(config, 1);
                WindEngine.TextInputState state = inputMethod.app.TextInputHandler.GetState();
                _ = OHInputMethod.OH_TextConfig_SetEnterKeyType(config, state.Multiline ? InputMethod_EnterKeyType.IME_ENTER_KEY_NEWLINE : InputMethod_EnterKeyType.IME_ENTER_KEY_UNSPECIFIED);
                _ = OHInputMethod.OH_TextConfig_SetSelection(config, state.SelectionAnchor, state.SelectionCaret);
                _ = OHInputMethod.OH_TextConfig_SetWindowId(config, inputMethod.app.NativeWindowId);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(GetTextConfig), ex);
            }
        }

        private void InsertText(InputMethod_TextEditorProxy* proxy, char* text, nuint length)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                if (inputMethod == null || text == null || length == 0 || length > int.MaxValue)
                {
                    return;
                }

                string committedText = new(text, 0, (int)length);
                inputMethod.ReplaceSelection(committedText);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(InsertText), ex);
            }
        }

        private void DeleteForward(InputMethod_TextEditorProxy* proxy, int length)
        {
            try
            {
                GetActiveInputMethod(proxy)?.DeleteText(false, length);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(DeleteForward), ex);
            }
        }

        private void DeleteBackward(InputMethod_TextEditorProxy* proxy, int length)
        {
            try
            {
                GetActiveInputMethod(proxy)?.DeleteText(true, length);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(DeleteBackward), ex);
            }
        }

        private void SendKeyboardStatus(InputMethod_TextEditorProxy* proxy, InputMethod_KeyboardStatus keyboardStatus)
        {
            try
            {
                if (GetActiveInputMethod(proxy) != null)
                {
                    Hilog.Info("WindEngine", $"OpenHarmony input method keyboard status: {(int)keyboardStatus}");
                }
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(SendKeyboardStatus), ex);
            }
        }

        private void SendEnterKey(InputMethod_TextEditorProxy* proxy, InputMethod_EnterKeyType enterKeyType)
        {
            try
            {
                GetActiveInputMethod(proxy)?.DispatchKey(KeyCodeEnter);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(SendEnterKey), ex);
            }
        }

        private void MoveCursor(InputMethod_TextEditorProxy* proxy, InputMethod_Direction direction)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                if (inputMethod == null)
                {
                    return;
                }

                int keyCode = direction switch
                {
                    InputMethod_Direction.IME_DIRECTION_UP => KeyCodeUp,
                    InputMethod_Direction.IME_DIRECTION_DOWN => KeyCodeDown,
                    InputMethod_Direction.IME_DIRECTION_LEFT => KeyCodeLeft,
                    InputMethod_Direction.IME_DIRECTION_RIGHT => KeyCodeRight,
                    _ => 0
                };
                if (keyCode != 0)
                {
                    inputMethod.DispatchKey(keyCode);
                }
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(MoveCursor), ex);
            }
        }

        private void SetSelection(InputMethod_TextEditorProxy* proxy, int start, int end)
        {
            try
            {
                GetActiveInputMethod(proxy)?.SetSelectionRange(start, end);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(SetSelection), ex);
            }
        }

        private void HandleExtendAction(InputMethod_TextEditorProxy* proxy, InputMethod_ExtendAction action)
        {
            try
            {
                GetActiveInputMethod(proxy)?.HandleEditAction(action);
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(HandleExtendAction), ex);
            }
        }

        private void GetLeftTextOfCursor(InputMethod_TextEditorProxy* proxy, int number, char* text, nuint* length)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                WindEngine.TextInputState state = inputMethod?.app.TextInputHandler.GetState();
                if (state == null)
                {
                    if (length != null)
                    {
                        *length = 0;
                    }

                    return;
                }

                int count = Math.Min(Math.Max(0, number), state.SelectionCaret);
                CopyTextToBuffer(state.Text.Substring(state.SelectionCaret - count, count), text, length);
            }
            catch (Exception ex)
            {
                if (length != null)
                {
                    *length = 0;
                }

                LogCallbackException(nameof(GetLeftTextOfCursor), ex);
            }
        }

        private void GetRightTextOfCursor(InputMethod_TextEditorProxy* proxy, int number, char* text, nuint* length)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                WindEngine.TextInputState state = inputMethod?.app.TextInputHandler.GetState();
                if (state == null)
                {
                    if (length != null)
                    {
                        *length = 0;
                    }

                    return;
                }

                int count = Math.Min(Math.Max(0, number), state.Text.Length - state.SelectionCaret);
                CopyTextToBuffer(state.Text.Substring(state.SelectionCaret, count), text, length);
            }
            catch (Exception ex)
            {
                if (length != null)
                {
                    *length = 0;
                }

                LogCallbackException(nameof(GetRightTextOfCursor), ex);
            }
        }

        private int GetTextIndexAtCursor(InputMethod_TextEditorProxy* proxy)
        {
            try
            {
                return GetActiveInputMethod(proxy)?.app.TextInputHandler.GetState().SelectionCaret ?? 0;
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(GetTextIndexAtCursor), ex);
                return 0;
            }
        }

        private int ReceivePrivateCommand(InputMethod_TextEditorProxy* proxy, InputMethod_PrivateCommand** privateCommand, nuint size)
        {
            return -1;
        }

        private int SetPreviewText(InputMethod_TextEditorProxy* proxy, char* text, nuint length, int start, int end)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                if (inputMethod == null || length > int.MaxValue || text == null && length > 0)
                {
                    return -1;
                }

                string preview = length == 0 ? string.Empty : new string(text, 0, (int)length);
                inputMethod.app.TextInputHandler.ApplyNativePreview(preview, start, end);
                return 0;
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(SetPreviewText), ex);
                return -1;
            }
        }

        private void FinishTextPreview(InputMethod_TextEditorProxy* proxy)
        {
            try
            {
                OpenHarmonyInputMethod inputMethod = GetActiveInputMethod(proxy);
                inputMethod?.app.TextInputHandler.ApplyNativeComposition(string.Empty, 0, 0);
                inputMethod?.RefreshTextState();
            }
            catch (Exception ex)
            {
                LogCallbackException(nameof(FinishTextPreview), ex);
            }
        }

        private static void LogCallbackException(string callbackName, Exception exception)
        {
            Hilog.Error("WindEngine", $"OpenHarmony input method callback {callbackName} failed: {exception}");
        }
    }
}
