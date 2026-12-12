using WindEngine.Input;
using WindEngine.App;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Windows;

internal sealed partial class MouseSmoke(AppHostServices services, WindowsHost host, bool checkPresentedPixels) : Application(services)
{
    private readonly IInputSource source = services.Input;
    private readonly ITextInputHandler textInput = services.TextInput;
    private bool captureChecked;

    protected override void OnUpdate(TimeSpan elapsed)
    {
        if (captureChecked) return;
        nint window = host.WindowHandle;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 2)) Check(!IsTouchWindow(window, out _));
        nint gestureStatus = SendMessageW(window, Win32Native.WM_TABLET_QUERYSYSTEMGESTURESTATUS, 0, 0);
        Check((gestureStatus & Win32Native.TABLET_DISABLE_PRESSANDHOLD) != 0);
        SendMessageW(window, Win32Native.WM_RBUTTONDOWN, 0x02, 0);
        Check(GetCapture() == window && source.GetMouseState().RightButton == InputButtonState.Pressed);
        SendMessageW(window, Win32Native.WM_RBUTTONUP, 0, 0);
        Check(GetCapture() != window && source.GetMouseState().RightButton == InputButtonState.Released);

        SendMessageW(window, 0x0207, 0x10, 0); // WM_MBUTTONDOWN
        Check(GetCapture() == window && source.GetMouseState().MiddleButton == InputButtonState.Pressed);
        SendMessageW(window, 0x0201, 0x11, 0); // WM_LBUTTONDOWN
        SendMessageW(window, 0x02A3, 0, 0); // WM_MOUSELEAVE
        SendMessageW(window, 0x0202, 0x10, 0); // WM_LBUTTONUP
        Check(GetCapture() == window && source.GetMouseState().MiddleButton == InputButtonState.Pressed);
        SendMessageW(window, 0x0208, 0, (12 << 16) | 0xfff0); // WM_MBUTTONUP outside
        Check(GetCapture() != window && !source.GetMouseState().AnyButtonPressed);
        Check(source.GetMouseState().Position == new InputPoint(-16, 12));

        SendMessageW(window, 0x020B, 1 << 16, 0);
        SendMessageW(window, 0x020B, 2 << 16, 0);
        Check(source.GetMouseState().XButton1 == InputButtonState.Pressed && source.GetMouseState().XButton2 == InputButtonState.Pressed);
        SendMessageW(window, 0x020C, 1 << 16, 0);
        Check(GetCapture() == window && source.GetMouseState().XButton1 == InputButtonState.Released);
        SendMessageW(window, 0x020C, 2 << 16, 0);
        Check(GetCapture() != window && !source.GetMouseState().AnyButtonPressed);

        var before = source.GetMouseState();
        SendMessageW(window, 0x020E, 120 << 16, 0); // WM_MOUSEHWHEEL
        Check(source.GetMouseState().HorizontalScrollWheelValue - before.HorizontalScrollWheelValue == 120);
        Check(source.GetMouseState().ScrollWheelValue == before.ScrollWheelValue);
        SendMessageW(window, 0x0207, 0x10, 0);
        ReleaseCapture(); // Windows synchronously sends WM_CAPTURECHANGED.
        Check(!source.GetMouseState().AnyButtonPressed);
        bool cancelled = false;
        while (source.TryDequeueInputEvent(out var e)) cancelled |= e.Kind == InputEventKind.CancelMouse;
        Check(cancelled);
        captureChecked = true;
        Console.WriteLine("Mouse capture, outside release, capture loss and horizontal wheel passed.");
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string expression = "")
    {
        if (!value) throw new InvalidOperationException(expression);
    }

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern bool IsTouchWindow(nint window, out uint flags);
    [DllImport("user32.dll")]
    private static extern nint GetCapture();
    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
}
