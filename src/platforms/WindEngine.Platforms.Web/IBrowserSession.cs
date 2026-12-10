namespace WindEngine.Platforms.Web
{
    // This narrow instance contract is exported by the game's Web entry point.
    public interface IBrowserSession
    {
        void ActivateNotification(string payload);
        void PumpLoop();
        bool Frame(double elapsedSeconds);
        void SetActive(bool active);
        void UpdateGravity(float x, float y, float z);
        void UpdateSurfaceSize(int width, int height);
        void UpdateSurfaceMetrics(int width, int height, float left, float top, float right, float bottom)
            => UpdateSurfaceSize(width, height);
        void UpdateTextInputOcclusion(int height) { }
        void UpdateFullScreenState(bool fullScreen);
        void UpdatePointerInput(double x, double y, bool leftDown, bool rightDown, int wheelDelta);
        void UpdateMouseButtons(double x, double y, int buttons, int wheelDelta, int horizontalDelta);
        void UpdateMouseInput(double x, double y, bool leftDown, bool rightDown, bool middleDown, int wheelDelta, int horizontalDelta);
        void UpdateTouchInput(int pointerId, double x, double y, int phase);
        void UpdateKeyboardInput(int keyCode, bool pressed);
        void UpdateGamepadInput(int deviceId, int buttons, float leftX, float leftY, float leftTrigger, float rightTrigger, float rightX, float rightY, int type);
        void UpdateSecondGamepadInput(int deviceId, int buttons, float leftX, float leftY, float leftTrigger, float rightTrigger, float rightX, float rightY, int type);
        void UpdateGamepadSlot(int slot, int deviceId, int buttons, float leftX, float leftY, float leftTrigger, float rightTrigger, float rightX, float rightY, int type);
        void ResetInput();
        void ClearPointerInput();
        void ClearKeyboardInput();
        void DispatchTextInputShortcut(int keyCode);
        void DispatchClipboardPaste(string text, string expectedText, int anchor, int caret, bool editing);
        void DispatchTextInput(string text);
        bool PerformAccessibilityAction(int id, string action, double value, string text);
        BrowserTextState DispatchTextEdit(int start, int end, string text, int anchor, int caret);
        BrowserTextState DispatchTextSelection(int anchor, int caret);
        void DispatchTextComposition(string text, int start, int length);
        void DispatchTextCompositionRange(string text, int start, int length, int replacementStart, int replacementEnd);
        void UpdateClipboardText(string text);
        void CompleteCacheFolder(int id, string error);
        void CompleteInteraction(int id, int status, string text, byte[] data);
        void Dispose();
    }

    public readonly record struct BrowserTextState(string Text, int SelectionAnchor, int SelectionCaret, int MaxLength, bool Multiline);
}
