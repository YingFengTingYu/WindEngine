using Vector2 = System.Numerics.Vector2;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;
using WindEngine.Samples;

namespace Hello.Avalonia;

internal sealed class KiteGame : Application
{
    private readonly Point[] triangle = new Point[3];
    private Vector2 target;
    private Vector2 center;
    private double seconds;
    private Task? probe;

    private readonly bool smoke;
    public KiteGame(AppHostServices services, bool smoke) : base(services) => this.smoke = smoke;

    protected override void OnInitialize()
    {
        Reset();
        probe = Loop.InvokeAsync(() => LoopProbe.RunAsync(this));
        Input.EventReceived += e =>
        {
            if (e.Kind == InputEventKind.Mouse && e.MouseState.LeftButton == InputButtonState.Pressed ||
                e.Kind == InputEventKind.Touch && e.TouchState.State is InputTouchState.Pressed or InputTouchState.Moved)
                target = e.LogicalPosition;
        };
    }

    internal void Reset() => center = target = new(510, 188);

    protected override void OnUpdate(TimeSpan elapsed)
    {
        if (probe?.IsFaulted == true) probe.GetAwaiter().GetResult();
        seconds += elapsed.TotalSeconds;
        if (smoke && seconds >= 0.5 && probe?.IsCompletedSuccessfully == true) RequestExit();
        int Held(KeyCode key) => Input.Keyboard.IsKeyUp(key) ? 0 : 1;
        target += new Vector2(Held(KeyCode.Right) - Held(KeyCode.Left), Held(KeyCode.Down) - Held(KeyCode.Up))
            * (float)elapsed.TotalSeconds * 330;
        target = Vector2.Clamp(target, new(45, 60), new(915, 458));
        center = Vector2.Lerp(center, target, 0.16f);
    }

    protected override void OnDraw(DrawingContext g, double interpolation)
    {
        g.Clear(new Color(119, 198, 212));
        var bounds = Viewport.EnclosingLogicalBounds;
        for (int y = 0; y < 540; y += 4)
        {
            int light = y / 5;
            g.Color = new Color(119 + light, 198 + light / 3, 212 + light / 8);
            g.FillRect(bounds.X, y, bounds.Width, 4);
        }

        g.Color = new Color(255, 235, 179);
        for (int i = -56; i <= 56; i++)
        {
            int w = (int)Math.Sqrt(56 * 56 - i * i);
            g.FillRect(755 - w, 133 + i, w * 2, 1);
        }

        // Three ridgelines extend to the edges of unusually wide or tall controls.
        for (int layer = 0; layer < 3; layer++)
        {
            g.Color = layer switch
            {
                0 => new Color(88, 156, 165),
                1 => new Color(48, 114, 131),
                _ => new Color(26, 69, 92)
            };
            for (int x = bounds.X; x < bounds.X + bounds.Width; x += 2)
            {
                double t = x * 0.008 + layer * 2.3;
                int y = 346 + layer * 64 + (int)(38 * Math.Sin(t) + 17 * Math.Cos(2.3 * t));
                g.FillRect(x, y, 2, bounds.Y + bounds.Height - y);
            }
        }

        int cx = (int)(center.X + 9 * Math.Sin(seconds * 1.3));
        int cy = (int)(center.Y + 6 * Math.Sin(seconds * 2.1));
        Point top = new(cx + 8, cy - 46), left = new(cx - 39, cy - 8);
        Point right = new(cx + 39, cy + 4), bottom = new(cx - 10, cy + 59);
        Point middle = new(cx, cy - 2);
        g.Color = new Color(255, 248, 220);
        g.DrawLine(238, bounds.Y + bounds.Height, cx, cy);
        Point prev = bottom;
        for (int i = 1; i <= 32; i++)
        {
            Point next = new(bottom.X - i * 3 + (int)(i * Math.Sin(i * 0.29 - seconds * 3) * 0.65), bottom.Y + 3 * i);
            g.DrawLine(prev.X, prev.Y, next.X, next.Y);
            if (i % 7 == 0) g.FillRect(next.X - 4, next.Y - 2, 9, 5);
            prev = next;
        }
        Face(top, left, middle, new Color(245, 85, 62));
        Face(top, middle, right, new Color(255, 180, 60));
        Face(middle, left, bottom, new Color(255, 223, 147));
        Face(middle, bottom, right, new Color(205, 53, 53));

        void Face(Point a, Point b, Point c, Color color)
        {
            triangle[0] = a;
            triangle[1] = b;
            triangle[2] = c;
            g.Color = color;
            g.PolyFill(triangle, 3, true);
        }
    }
}
