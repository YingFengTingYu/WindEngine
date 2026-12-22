using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Platforms.PS4.Homebrew;

internal sealed class ImeChecks(AppHostServices services) : Application(services)
{
    private PS4Keyboard keyboard;
    private int stage, edits;

    internal static void Run()
    {
        using (var host = new PS4Host(services => new ImeChecks(services), new()
        {
            EnableAudio = false, EnableSoftwareKeyboard = true
        }))
        {
            host.Run();
            if (((ImeChecks)host.Application).stage != 6) throw new Exception("Incomplete IME test.");
        }
        Console.WriteLine("IME PASS exit=0");
    }

    private static TextInputState Start => new("Pad", 3, 3, 64, default, default);

    protected override void OnInitialize()
    {
        keyboard = (PS4Keyboard)UI.Services.TextInput;
        keyboard.TextEdit += (_, args) =>
        {
            var edit = args.Edit;
            if (++edits != 1 || stage != 1 || edit.Kind != TextInputEditKind.ReplaceRange ||
                edit.ReplacementStart != 0 || edit.ReplacementEnd != 3 || edit.SelectionCaret != 4 ||
                edit.SelectionAnchor != 4 || edit.Text.Length != 4 || !edit.Text.Contains("Pad"))
                throw new Exception("Unexpected IME edit.");
            args.AcceptedState = new(edit.Text, 4, 4, 64, default, default);
            Console.WriteLine("IME accepted replacement [0..3) length=4");
        };
        keyboard.StartTextInput(Start);
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(14, 23, 30));
        if (Input.GetGamepad(0).Buttons != InputGamePadButtons.None)
            throw new Exception("Controller command leaked through IME.");
        switch (stage)
        {
            case 0:
                if (!keyboard.Editing) return;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                Console.WriteLine("IME WAIT edit");
                break;
            case 1:
                if (keyboard.Editing) return;
                if (edits != 1) throw new Exception("Missing IME edit.");
                keyboard.UpdateTextInputState(Start);
                Console.WriteLine("IME WAIT reopen");
                break;
            case 2:
                if (!keyboard.Editing) return;
                Console.WriteLine("IME WAIT cancel");
                break;
            case 3:
                if (keyboard.Editing) return;
                keyboard.StartTextInput(Start);
                break;
            case 4:
                if (!keyboard.Editing) return;
                keyboard.StopTextInput();
                if (keyboard.Enabled || keyboard.Editing) throw new Exception("Modal keyboard still open.");
                keyboard.StartTextInput(Start);
                break;
            case 5:
                if (!keyboard.Editing) return;
                keyboard.UpdateTextInputState(TextInputState.CreateEmpty());
                stage = 6;
                return;
            case 6:
                if (keyboard.Editing || edits != 1) throw new Exception("Unexpected stale IME commit.");
                keyboard.StopTextInput();
                try
                {
                    using var editor = new PS4ImeDialog(keyboard.UserId, new("", 0, 0, 64, default, default) { IsSecure = true });
                    throw new Exception("Secure field reached emulator IME.");
                }
                catch (NotSupportedException) { }
                Console.WriteLine("IME cancel, abort, stale editor and secure refusal PASS");
                RequestExit();
                return;
        }
        ++stage;
    }
}
