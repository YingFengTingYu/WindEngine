using System.Text;
using Beacon.Simulation;
using WindEngine;
using WindEngine.App;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Resources;

namespace Beacon.Client;

public sealed class FirstGame(AppHostServices services) : Application(services)
{
    private double position = .5;
    private double previous = .5;
    private int direction;
    private Font captionFont = null!;
    private string caption = "";

    protected override void OnInitialize()
    {
        Resources.MountAssetCatalog("beacon", "beacon.catalog");
        using var message = Resources.Get<BinaryResource>(new ResourceId("beacon", "Controls")).Load();
        caption = Encoding.UTF8.GetString(message.Value.Bytes.Span).Trim();
        captionFont = Fonts.Create(20);
        Input.EventReceived += ReadInput;
    }

    private void ReadInput(InputEvent input)
    {
        if (input.Kind == InputEventKind.Reset || (input.Kind == InputEventKind.Keyboard && input.HandledByUI))
        {
            direction = 0;
            return;
        }
        if (input.Kind != InputEventKind.Keyboard)
            return;

        var keys = input.KeyboardState;
        direction = (keys.IsKeyUp(KeyCode.Right) ? 0 : 1) - (keys.IsKeyUp(KeyCode.Left) ? 0 : 1);
    }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        previous = position;
        position = PlayerMotion.Move(position, direction, elapsed.TotalSeconds);
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        var bounds = Viewport.EnclosingLogicalBounds;
        Draw(graphics, bounds.X, bounds.Y, bounds.Width, bounds.Height, previous + (position - previous) * interpolation);
        graphics.SetFont(captionFont);
        graphics.SetColor(Color.White);
        graphics.DrawString(caption, bounds.X + 24, bounds.Y + 42);
    }

    public static void Draw(DrawingContext graphics, int x, int y, int width, int height, double position)
    {
        int floor = y + height * 3 / 4;
        int size = Math.Max(1, Math.Min(width, height) / 7);
        graphics.SetColor(new Color(16, 29, 46));
        graphics.FillRect(x, y, width, height);
        graphics.SetColor(new Color(35, 58, 79));
        graphics.FillRect(x, floor, width, y + height - floor);
        graphics.SetColor(new Color(83, 127, 147));
        graphics.FillRect(x, floor, width, 2);
        int left = x + (int)(width * position) - size / 2;
        graphics.SetColor(new Color(104, 223, 195));
        graphics.FillRect(left, floor - size, size, size);
        graphics.SetColor(new Color(248, 207, 117));
        graphics.FillRect(left + size / 4, floor - size * 3 / 4, size / 2, Math.Max(1, size / 6));
    }

    protected override void OnActiveChanged(bool active)
    {
        if (!active)
            direction = 0;
    }

    protected override void OnDispose()
    {
        Input.EventReceived -= ReadInput;
        captionFont?.Dispose();
    }
}
