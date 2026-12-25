using SDL;
using static SDL.SDL3;
using WindEngine.Hosts.SDL3;
using WindEngine.Hosts.SDL3.Audio;
using WindEngine.Hosts.SDL3.Input;
using WindEngine.Input;

if (args is ["--pacing"])
{
    var storage = Directory.CreateTempSubdirectory("WindEngine-sdl3-");
    try
    {
        using var host = new SdlHost(new SdlWindowOptions("SDL3 pacing", storage.FullName)
        {
            Width = 480, Height = 270, EnableAudio = false
        });
        SdlPacingSmoke.Run(host.Run);
    }
    finally { storage.Delete(true); }
    return;
}

static void Check(bool valid, string message)
{
    if (!valid)
    {
        throw new InvalidOperationException(message);
    }
}

var options = SdlWindowOptions.ForGame("SDL3 tests", "windengine-sdl3-test");
Check(Path.IsPathFullyQualified(options.StorageDirectory), "Storage root");
if (OperatingSystem.IsWindows())
{
    string profile = options.StorageDirectory;
    string scope = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(profile).ToUpperInvariant())).AsSpan(0, 16));
    const string payload = "通知/1 2";
    string uri = $"wind-notify-{scope}://open/{Uri.EscapeDataString(payload)}";
    Check(SdlNotifications.TryDecodeActivation(profile, uri, out string value) && value == payload &&
        !SdlNotifications.TryDecodeActivation(profile + "-other", uri, out _), "Windows toast profile");
}

var source = new SdlInputSource();
source.SetWindowSize(320, 180, 640, 360);
source.OnMouseMotion(new() { x = 11.5f, y = 23 });
source.OnMouseWheel(new() { x = .5f, y = -1f });
Check(source.GetMouseState() is { Position: { X: 23, Y: 46 }, HorizontalScrollWheelValue: 60, ScrollWheelValue: -120 }, "High DPI mouse and wheel");
source.OnKeyDown(new() { key = SDL_Keycode.SDLK_LCTRL });
source.OnKeyDown(new() { key = SDL_Keycode.SDLK_RCTRL });
source.OnKeyUp(new() { key = SDL_Keycode.SDLK_LCTRL });
Check(!source.GetKeyboardState().IsKeyUp(KeyCode.Control), "Right Control must remain pressed");
source.OnTouchFinger(new() { touchID = (SDL_TouchID)1, x = .25f, y = .5f }, SDL_EventType.SDL_EVENT_FINGER_DOWN);
source.OnTouchFinger(new() { touchID = (SDL_TouchID)2, x = .75f, y = .5f }, SDL_EventType.SDL_EVENT_FINGER_DOWN);
Check(source.GetTouchState().Count == 2, "Identical finger IDs on different devices must stay distinct");
source.OnTouchFinger(new() { touchID = (SDL_TouchID)1 }, SDL_EventType.SDL_EVENT_FINGER_CANCELED);
Check(source.GetTouchState().Single().Position == new InputPoint(480, 180), "Finger cancellation");
source.OnWindowFocusLost();
Check(source.GetKeyboardState().IsKeyUp(KeyCode.Control) && source.GetTouchState().Count == 0 &&
    source.TryDequeueInputEvent(out var reset) && reset.Kind == InputEventKind.Reset && !source.TryDequeueInputEvent(out _), "Focus reset");

unsafe
{
    SDL_SetHintWithPriority("SDL_VIDEO_DRIVER", "dummy", SDL_HintPriority.SDL_HINT_OVERRIDE);
    SDL_SetHintWithPriority("SDL_AUDIO_DRIVER", "dummy", SDL_HintPriority.SDL_HINT_OVERRIDE);
    SDL_SetHintWithPriority("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1", SDL_HintPriority.SDL_HINT_OVERRIDE);
    Check(SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_AUDIO | SDL_InitFlags.SDL_INIT_GAMEPAD), SDL_GetError());
    SDL_Window* window = SDL_CreateWindow("SDL3 test", 320, 180, SDL_WindowFlags.SDL_WINDOW_HIDDEN);
    try
    {
        Check(window != null && SDL_GetCurrentVideoDriver() == "dummy", "Dummy SDL3 window");
        using var input = new SdlTextInputHandler(window);
        string composition = "", committed = "";
        input.TextComposition += (_, args) => composition = args.Text;
        input.TextInput += (_, args) => committed += args.Text;
        input.StartTextInput(TextInputState.CreateEmpty());
        input.OnTextInput("unfocused");
        input.OnWindowFocusGained();
        const string text = "拼音😀长文本输入测试，超过三十二字节";
        input.SetClipboardText(text);
        Check(input.GetClipboardText() == text, "UTF-8 clipboard");
        input.OnTextComposition(text, 2, 1);
        Check(input.IsComposing && composition == text, "Preedit");
        var selection = SdlTextInputHandler.CreateComposition(text, 2, 1);
        Check(selection.SelectionStart == 2 && selection.SelectionLength == 2, "UTF-16 surrogate pair");
        var rect = SdlTextInputHandler.ToWindowRect(new TextInputRectangle(11, 9, 1, 22), 2, 1.5);
        Check((rect.x, rect.y, rect.w, rect.h) == (5, 6, 1, 15), "IME placement");
        input.OnWindowFocusLost();
        Check(!input.IsComposing && composition == "", "Clear composition on blur");
        input.OnWindowFocusGained();
        input.OnTextInput(text);
        input.StopTextInput();
        input.OnTextInput("late");
        Check(committed == text, "Only focused text is committed");

        SDL_VirtualJoystickDesc gamepad = new()
        {
            version = (uint)sizeof(SDL_VirtualJoystickDesc),
            type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD,
            naxes = 6,
            nbuttons = 15,
            button_mask = 0x7fff,
            axis_mask = 63
        };
        SDL_JoystickID id = SDL_AttachVirtualJoystick(&gamepad);
        Check((uint)id != 0, SDL_GetError());
        source.OnControllerDevice(new() { which = id }, SDL_EventType.SDL_EVENT_GAMEPAD_ADDED);
        SDL_Joystick* joystick = SDL_GetJoystickFromID(id);
        Check(joystick != null && SDL_SetJoystickVirtualButton(joystick, 0, true), "Virtual gamepad");
        SDL_UpdateGamepads();
        source.SelectController((int)id);
        InputGamePadState state = source.GetGamePads()[0];
        Check(source.ActiveGamepadId == (int)id && state.Buttons.HasFlag(InputGamePadButtons.A), $"Gamepad south button {state}");
        source.OnControllerDevice(new() { which = id }, SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED);
        SDL_DetachVirtualJoystick(id);
        Check(source.ActiveGamepadId == null && !source.GetGamePads()[0].IsConnected, "Gamepad removal");

        using var output = new SdlAudioEngine();
        using var capture = new SdlMicrophone();
        short[] samples = new short[256];
        Check(SpinWait.SpinUntil(() => capture.Read(samples) > 0, TimeSpan.FromSeconds(3)), "Audio capture timed out");
        Console.WriteLine($"PASS SDL {SDL_GetVersion()} input, IME, clipboard, gamepad hotplug and audio streams");
    }
    finally
    {
        source.DisposeGameControllers();
        if (window != null)
        {
            SDL_DestroyWindow(window);
        }

        SDL_Quit();
    }
}
