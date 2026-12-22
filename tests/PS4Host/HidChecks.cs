using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Platforms.PS4.Homebrew;
using MouseSample = OpenOrbis.ShadPS4.Mouse.OrbisMouseData;

internal sealed class HidChecks(AppHostServices services, bool pointer) : Application(services)
{
    private bool started, pressed, moved, down, up;
    private bool b, n, finished;
    private string text = "";

    internal static void Run(bool pointer)
    {
        VerifyTranslation();
        using (var host = new PS4Host(services => new HidChecks(services, pointer), new()
        {
            EnableAudio = false, EnableMouse = pointer, EnableKeyboard = !pointer
        }))
        {
            host.Run();
            if (!((HidChecks)host.Application).finished) throw new Exception("Incomplete HID test.");
        }
        Console.WriteLine("HID PASS exit=0");
    }

    protected override void OnInitialize()
    {
        if (!pointer)
        {
            UI.Services.TextInput.TextInput += (_, e) => text += e.Text;
            UI.Services.TextInput.StartTextInput(TextInputState.CreateEmpty());
        }
        Input.EventReceived += e =>
        {
            if (e.Kind == InputEventKind.Mouse)
            {
                var state = e.MouseState;
                if (state.Position.X >= 0 && state.Position != new InputPoint(640, 360)) moved = true;
                if (state.LeftButton == InputButtonState.Pressed) down = true;
                else if (down) up = true;
            }
            if (e.Kind != InputEventKind.Keyboard) return;
            b |= !e.KeyboardState.IsKeyUp((KeyCode)'B');
            n |= !e.KeyboardState.IsKeyUp((KeyCode)'N');
        };
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(20, 20, 24));
        if (!started)
        {
            started = true;
            Console.WriteLine("HID WAIT press");
            return;
        }
        if (pointer)
        {
            if (!moved || !down || !up || Input.Mouse.ScrollWheelValue != InputMouseState.WheelDeltaPerStep) return;
            Console.WriteLine($"HID mouse moved, down/up queued, wheel={Input.Mouse.ScrollWheelValue}");
        }
        else if (!pressed)
        {
            if (!b || !n || !text.Contains('b') || !text.Contains('n')) return;
            Console.WriteLine("HID WAIT release");
            pressed = true;
            return;
        }
        else
        {
            if (Input.Keyboard.PressedKeys.Count != 0) return;
            Console.WriteLine("HID keyboard B, N, committed text and release");
        }
        finished = true;
        RequestExit();
    }

    private static void VerifyTranslation()
    {
        var keys = new PS4Keyboard();
        string received = "";
        var repeat = KeyCode.Unknown;
        keys.TextInput += (_, e) => received += e.Text;
        keys.StartTextInput(TextInputState.CreateEmpty());
        keys.Update([4, 225], 0, 0);    // Shift+A. The modifier follows the letter in SDL scancode order.
        keys.Update([4, 225], 0, 499);
        keys.Update([4, 225], 0, 501);
        keys.Update([5], 1, 510);     // Ctrl+B must not emit a printable character.
        keys.Update([45], 2, 520);
        keys.Update([42], 0, 530);
        keys.Update([42], 0, 1040);
        keys.PumpText(key => repeat = key);
        if (received != "AA_" || repeat != KeyCode.Back) throw new Exception("Text translation or repeat failed.");
        keys.Update([7], 0, 1050);
        keys.Suspend();
        keys.Update([7], 0, 1700);
        keys.Update([], 0, 1800);
        keys.Update([57, 8], 0, 1900);
        keys.PumpText(_ => throw new Exception("Unexpected repeat after suspend."));
        if (received != "AA_E") throw new Exception("Key suppression failed.");
        keys.StopTextInput();

        using var hid = new PS4Hid(new PS4HostOptions());
        hid.Apply(new MouseSample { connected = 1, x_axis = 10000, y_axis = -10000, buttons = 31, wheel = -1, tilt = 2 });
        var sample = hid.Mouse;
        if (sample.Position != new InputPoint(1279, 0) || sample.MiddleButton != InputButtonState.Pressed ||
            sample.XButton1 != InputButtonState.Pressed || sample.XButton2 != InputButtonState.Pressed ||
            sample.RightButton != InputButtonState.Pressed || sample.ScrollWheelValue != -120 ||
            sample.HorizontalScrollWheelValue != 240) throw new Exception("Mouse decode failed.");
        hid.Apply(default);
        if (hid.Mouse.AnyButtonPressed || hid.Mouse.Position.X >= 0 || hid.Mouse.ScrollWheelValue != -120)
            throw new Exception("Mouse disconnect failed.");
    }
}
