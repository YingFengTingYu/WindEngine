using System;
using System.Collections.Generic;
using UnityEngine;
using Key = UnityEngine.KeyCode;

namespace WindEngine.Platforms.Unity;

internal sealed class UnityDesktopInput : IInputSource, ITextInputHandler, IClipboardHandler
{
    private static readonly (Key Native, KeyCode Wind)[] Keys = CreateBindings();
    private readonly List<KeyCode> pressed = new();
    private InputKeyboardState last = InputKeyboardState.Empty;
    private string composition = string.Empty;
    private int wheel;
    public int? MaximumTouchCount => 0;
    public InputGamePadState GetGamePadState() => default;
    public IReadOnlyList<InputTouch> GetTouchState() => Array.Empty<InputTouch>();
    public void SetTouchDisplaySize(int width, int height) { }
    private static (Key, KeyCode)[] CreateBindings()
    {
        var bindings = new List<(Key, KeyCode)> {
            (Key.Space,KeyCode.Space), (Key.Backspace,KeyCode.Back), (Key.Return,KeyCode.Return), (Key.KeypadEnter,KeyCode.Return),
            (Key.LeftShift,KeyCode.LShift), (Key.RightShift,KeyCode.RShift), (Key.LeftShift,KeyCode.Shift), (Key.RightShift,KeyCode.Shift),
            (Key.LeftControl,KeyCode.Control), (Key.RightControl,KeyCode.Control), (Key.LeftAlt,KeyCode.Menu), (Key.RightAlt,KeyCode.Menu),
            (Key.Escape,KeyCode.Escape), (Key.Tab,KeyCode.Tab), (Key.LeftArrow,KeyCode.Left), (Key.RightArrow,KeyCode.Right),
            (Key.DownArrow,KeyCode.Down), (Key.UpArrow,KeyCode.Up), (Key.Delete,KeyCode.Delete), (Key.Insert,KeyCode.Insert),
            (Key.Home,KeyCode.Home), (Key.End,KeyCode.End), (Key.PageUp,KeyCode.Prior), (Key.PageDown,KeyCode.Next)
        };
        for (int i = 0; i < 26; i++) bindings.Add((Key.A + i, (KeyCode)('A' + i)));
        for (int i = 0; i < 10; i++) { bindings.Add((Key.Alpha0 + i, (KeyCode)('0' + i))); bindings.Add((Key.Keypad0 + i, KeyCode.Numpad0 + i)); }
        for (int i = 0; i < 12; i++) bindings.Add((Key.F1 + i, KeyCode.F1 + i));
        return bindings.ToArray();
    }
    public InputKeyboardState GetKeyboardState()
    {
        pressed.Clear();
        bool changed = false;
        foreach (var (native, wind) in Keys)
        {
            if (!UnityEngine.Input.GetKey(native) || pressed.Contains(wind)) continue;
            pressed.Add(wind);
            changed |= last.IsKeyUp(wind);
        }
        if (changed || last.PressedKeys.Count != pressed.Count) last = pressed.Count == 0 ? InputKeyboardState.Empty : new InputKeyboardState(pressed);
        return last;
    }
    public InputMouseState GetMouseState()
    {
        var p = UnityEngine.Input.mousePosition;
        return new InputMouseState(new InputPoint(p.x, Screen.height - 1 - p.y), Button(0), Button(1), wheel);
    }
    private static InputButtonState Button(int index) => UnityEngine.Input.GetMouseButton(index) ? InputButtonState.Pressed : InputButtonState.Released;
    public void Sample()
    {
        wheel += Mathf.RoundToInt(UnityEngine.Input.mouseScrollDelta.y * 120);
        if (!Enabled) return;
        string current = UnityEngine.Input.compositionString;
        if (current != composition)
        {
            composition = current;
            TextComposition?.Invoke(this, new TextCompositionEventArgs(current, current.Length, 0));
        }
        foreach (char c in UnityEngine.Input.inputString)
            if (!char.IsControl(c)) TextInput?.Invoke(this, new TextInputReceivedEventArgs(c));
    }
    public bool Enabled { get; private set; }
    public int VirtualKeyboardHeight => 0;
    public event EventHandler<TextInputReceivedEventArgs> TextInput;
    public event EventHandler<TextCompositionEventArgs> TextComposition;
    public void StartTextInput(TextInputState state) { Enabled = true; UnityEngine.Input.imeCompositionMode = IMECompositionMode.On; UpdateTextInputState(state); }
    public void UpdateTextInputState(TextInputState state) => UnityEngine.Input.compositionCursorPos = new UnityEngine.Vector2(state.CaretRectangle.X, state.CaretRectangle.Y + state.CaretRectangle.Height);
    public void StopTextInput() { Enabled = false; composition = string.Empty; UnityEngine.Input.imeCompositionMode = IMECompositionMode.Auto; }
    public string GetClipboardText() => GUIUtility.systemCopyBuffer;
    public void SetClipboardText(string text) => GUIUtility.systemCopyBuffer = text;
}
