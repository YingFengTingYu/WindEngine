using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Platforms.PS4.Homebrew;
using Buttons = WindEngine.Input.InputGamePadButtons;

internal sealed class MultiplayerChecks(AppHostServices services) : Application(services)
{
    private int step, firstId, secondId;
    private readonly HashSet<int> contacts = new();

    internal static void Run()
    {
        using (var host = new PS4Host(services => new MultiplayerChecks(services), new()
        {
            OutputWidth = 1920, OutputHeight = 1080, MapTouchpadToScreen = true, EnableAudio = false
        }))
        {
            if (host.DisplayWidth != 1920 || host.DisplayHeight != 1080 ||
                host.BackBufferWidth != 1920 || host.BackBufferHeight != 1080) throw new Exception("Expected 1080p.");
            host.Run();
            if (((MultiplayerChecks)host.Application).step != 6) throw new Exception("Multiplayer sequence incomplete.");
        }
        Console.WriteLine("MULTI PASS exit=0");
    }

    protected override void OnInitialize()
    {
        if (Input.MaximumTouchCount != 8) throw new Exception("Expected two fingers on each of four pads.");
        Input.EventReceived += e =>
        {
            if (e.Kind != InputEventKind.Touch) return;
            if (e.TouchState.State == InputTouchState.Pressed)
            {
                int expectedX = (e.TouchState.Id >> 8) switch { 0 => 960, 2 => 480, _ => 0 };
                if (expectedX == 0 || !contacts.Add(e.TouchState.Id) ||
                    Math.Abs(e.TouchState.Position.X - expectedX) > 2 || Math.Abs(e.TouchState.Position.Y - 540) > 2 ||
                    Math.Abs(e.LogicalPosition.X - expectedX * 2 / 3) > 2 || Math.Abs(e.LogicalPosition.Y - 360) > 2)
                    throw new Exception("Touch was not projected from VideoOut to logical pixels.");
                Console.WriteLine($"MULTI touch id={e.TouchState.Id} px={e.TouchState.Position.X},{e.TouchState.Position.Y} logical={e.LogicalPosition.X},{e.LogicalPosition.Y}");
            }
            if (e.TouchState.State == InputTouchState.Released && !contacts.Remove(e.TouchState.Id))
                throw new Exception("Unexpected touch release.");
        };
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(8, 24, 32));
        var a = Input.GetGamepad(0);
        var b = Input.GetGamepad(1);
        var c = Input.GetGamepad(2);
        var d = Input.GetGamepad(3);
        if (!a.IsConnected || step > 0 && a.DeviceId != firstId) throw new Exception("First player changed.");
        switch (step)
        {
            case 0:
                firstId = a.DeviceId;
                if (b.IsConnected) throw new Exception("Use a profile with only the first virtual user.");
                Console.WriteLine("MULTI WAIT attach");
                break;
            case 1:
                if (!b.IsConnected) return;
                secondId = b.DeviceId;
                if (firstId == secondId || Input.GetGamepadCapabilities(1).Rumble != GamepadRumble.DualMotor)
                    throw new Exception("Unexpected second controller.");
                Console.WriteLine($"MULTI users={firstId},{secondId} video=1920x1080");
                Console.WriteLine("MULTI WAIT full");
                break;
            case 2:
                if (!c.IsConnected || !d.IsConnected) return;
                if (!b.IsConnected || b.DeviceId != secondId ||
                    new HashSet<int> { firstId, secondId, c.DeviceId, d.DeviceId }.Count != 4)
                    throw new Exception("User collision.");
                Console.WriteLine($"MULTI users={firstId},{secondId},{c.DeviceId},{d.DeviceId}");
                Console.WriteLine("MULTI WAIT press");
                break;
            case 3:
                if (contacts.Count != 2 || a.Buttons != (Buttons.A | Buttons.Back) || b.Buttons != Buttons.B ||
                    c.Buttons != (Buttons.X | Buttons.Back) || d.Buttons != Buttons.Y) return;
                if (Input.Touches.Count != 2 || !Input.SetGamepadVibration(0, .1875f, 0, TimeSpan.FromMilliseconds(250))
                    || !Input.SetGamepadVibration(1, 0, .125f, TimeSpan.FromMilliseconds(500)))
                    throw new Exception("Touch or dual rumble command failed.");
                Console.WriteLine($"MULTI buttons={(int)a.Buttons:x4}/{(int)b.Buttons:x4}/{(int)c.Buttons:x4}/{(int)d.Buttons:x4} independent vibration accepted");
                Console.WriteLine("MULTI WAIT release");
                break;
            case 4:
                if (contacts.Count != 0 || a.Buttons != 0 || b.Buttons != 0 || c.Buttons != 0 || d.Buttons != 0 ||
                    Input.Touches.Count != 0) return;
                if (!b.IsConnected || b.DeviceId != secondId || !Input.SetGamepadVibration(0, 0, 0, TimeSpan.Zero))
                    throw new Exception("The second user disappeared early.");
                Console.WriteLine("MULTI WAIT detach");
                break;
            case 5:
                if (b.IsConnected || c.IsConnected || d.IsConnected) return;
                if (Input.SetGamepadVibration(1, .1f, .1f, TimeSpan.FromMilliseconds(10)))
                    throw new Exception("The removed pad accepted a command.");
                RequestExit();
                break;
        }
        step++;
    }
}
