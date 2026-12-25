using WindEngine.Input;
using WindEngine.Hosts.SDL2.Input;
using WindEngine.Hosts.SDL2.Notifications;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Hosts.SDL2;

if (args is ["--pacing"])
{
    var storage = Directory.CreateTempSubdirectory("WindEngine-sdl2-");
    try
    {
        using var host = new SdlHost(new SdlWindowOptions("SDL2 pacing", storage.FullName)
        {
            Width = 480, Height = 270, EnableAudio = false,
            Backend = WindEngine.Graphics.Rendering.GraphicsBackend.OpenGL
        });
        SdlPacingSmoke.Run(host.Run);
    }
    finally { storage.Delete(true); }
    return;
}

unsafe
{
    // Sizes and offsets from the SDL 2.32.10 headers.
    Equal(56, sizeof(SdlEvent), nameof(SdlEvent));
    Equal(72, sizeof(SdlSysWmInfo), nameof(SdlSysWmInfo));
    Equal(8, Marshal.OffsetOf<SdlSysWmInfo>(nameof(SdlSysWmInfo.Info)).ToInt32(), "SDL_SysWMinfo.info");
    Equal(16 + 2 * IntPtr.Size, sizeof(SdlAudioSpec), nameof(SdlAudioSpec));
    Equal(16, Marshal.OffsetOf<SdlAudioSpec>(nameof(SdlAudioSpec.Callback)).ToInt32(), "SDL_AudioSpec.callback");
    Equal(16 + IntPtr.Size, Marshal.OffsetOf<SdlAudioSpec>(nameof(SdlAudioSpec.UserData)).ToInt32(), "SDL_AudioSpec.userdata");
    Equal(36, sizeof(SdlSensorEventData), nameof(SdlSensorEventData));
    Equal(44, sizeof(SdlSensorEventPacked4), nameof(SdlSensorEventPacked4));
    Equal(36, Marshal.OffsetOf<SdlSensorEventPacked4>(nameof(SdlSensorEventPacked4.TimestampUs)).ToInt32(), "packed SDL_SensorEvent.timestamp_us");
    Equal(0x305u, (uint)SdlEventType.TextEditingExt, "SDL_TEXTEDITING_EXT");
    Equal(IntPtr.Size == 8 ? 32 : 24, sizeof(SdlTextEditingExtEvent), nameof(SdlTextEditingExtEvent));
    Equal(IntPtr.Size == 8 ? 16 : 12, Marshal.OffsetOf<SdlTextEditingExtEvent>(nameof(SdlTextEditingExtEvent.Text)).ToInt32(), "SDL_TextEditingExtEvent.text");

    // WindEngine's 32-bit desktop target is Windows. Its SDL build packs this field to four bytes.
    if (OperatingSystem.IsWindows() || IntPtr.Size == 8)
    {
        const ulong timestamp = 0x0123456789abcdef;
        int timestampOffset = IntPtr.Size == 4 ? 36 : 40;
        SdlEvent sensorEvent = default;
        Unsafe.WriteUnaligned((byte*)&sensorEvent + timestampOffset, timestamp);
        Equal(timestamp, sensorEvent.SensorTimestampUs, "SDL_SensorEvent timestamp");
    }
}

Console.WriteLine($"PASS SDL2 ABI layouts ({RuntimeInformation.ProcessArchitecture})");

const string sample = "拼😀音";
var linuxComposition = SdlTextInputHandler.CreateComposition(sample, 1, 1, scalarOffsets: true);
Equal(1, linuxComposition.SelectionStart, "Linux selection start");
Equal(2, linuxComposition.SelectionLength, "Linux selection includes both UTF-16 units");
Equal(3, SdlTextInputHandler.CreateComposition(sample, 2, -1, scalarOffsets: true).SelectionStart, "Linux caret after a supplementary character");
Equal(3, SdlTextInputHandler.CreateComposition(sample, 3, 0, scalarOffsets: false).SelectionStart, "Win32 and Cocoa UTF-16 caret");
Equal(sample.Length, SdlTextInputHandler.CreateComposition(sample, -1, -1, scalarOffsets: true).SelectionStart, "Unspecified IME caret");
var rect = SdlTextInputHandler.ToWindowRect(new TextInputRectangle(11, 9, 1, 22), 2, 1.5);
Equal((5, 6, 1, 15), (rect.X, rect.Y, rect.Width, rect.Height), "High DPI candidate rectangle encloses the drawable caret");

RunNativeTextInput();
Console.WriteLine("PASS SDL2 text input geometry, extended preedit and focus lifecycle");

// A persisted toast URI identifies the Windows save directory regardless of path casing.
var profile = Path.Combine(Path.GetTempPath(), "wind-profile");
string scope = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(profile).ToUpperInvariant())).AsSpan(0, 16));
const string payload = "菜地/1 2";
string uri = "wind-notify-" + scope + "://open/" + Uri.EscapeDataString(payload);
if (!Win32Notifications.TryDecodeActivation(profile.ToUpperInvariant() + Path.DirectorySeparatorChar, uri, out var value) || value != payload ||
    Win32Notifications.TryDecodeActivation(profile + "2", uri, out _))
    throw new InvalidOperationException("Wrong Win32 toast profile activation.");
if (OperatingSystem.IsWindows() && (!SdlNotifications.TryDecodeActivation(profile, uri, out value) || value != payload))
    throw new InvalidOperationException("SDL did not decode a Windows toast launch URI.");
Console.WriteLine("PASS Win32 toast activation profile");

static unsafe void RunNativeTextInput()
{
    // The dummy driver keeps this regression independent of the desktop and system clipboard.
    SdlNative.SetHintWithPriority("SDL_VIDEODRIVER", "dummy", SdlHintPriority.Override);
    if (SdlNative.Init(SdlNative.InitVideo) != 0)
        throw new InvalidOperationException(SdlNative.GetErrorMessage());

    try
    {
        using var input = new SdlTextInputHandler();
        string preview = "", committed = "";
        int selections = 0;
        input.TextComposition += (_, args) =>
        {
            preview = args.Text;
            selections++;
        };
        input.TextInput += (_, args) => committed += args.Text;
        input.StartTextInput(TextInputState.CreateEmpty());
        input.OnTextInput("unfocused");
        Equal("", committed, "Unfocused editor ignores text");

        input.OnWindowFocusGained();
        const string preedit = "拼音候选字符串😀这段预编辑超过旧缓冲区";
        Equal(0, SdlNative.SetClipboardText(preedit), "Allocate text using the SDL dummy driver");
        input.OnExtendedTextComposition(new() { Text = SdlNative.GetClipboardText(), Start = 3, Length = 0 });
        Equal(preedit, preview, "Read the entire native UTF-8 preedit");
        Equal(true, input.IsComposing, "Extended event starts composition");
        input.OnWindowFocusLost();
        Equal("", preview, "Focus loss clears preedit");
        Equal(false, input.IsComposing, "Focus loss ends composition");
        input.OnExtendedTextComposition(new() { Text = SdlNative.GetClipboardText() });
        Equal(2, selections, "Unfocused window discards a late extended event");

        input.OnWindowFocusGained();
        input.OnTextComposition("新", 1, 0);
        input.OnTextInput("新");
        Equal("新", committed, "The focused editor commits after focus returns");
        Equal("", preview, "Commit clears preedit");
        input.StopTextInput();
        input.OnTextInput("late");
        Equal("新", committed, "Stopped editor ignores late input");
    }
    finally
    {
        SdlNative.Quit();
    }
}

static void Equal<T>(T expected, T actual, string name) where T : IEquatable<T>
{
    if (!actual.Equals(expected))
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
    }
}
