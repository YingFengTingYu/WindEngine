using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.App;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.Haiku;
using WindEngine.Samples;

namespace Hello.Haiku;

public static class Entry
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Run(nint services)
    {
        try
        {
            bool smoke = Environment.GetEnvironmentVariable("WINDENGINE_HAIKU_SMOKE") == "1";
            var host = new HaikuHost(services, new()
            {
                Title = "WindEngine · Haiku", ApplicationId = "windengine-hello", Width = 960, Height = 540
            });
            if (Environment.GetEnvironmentVariable("WINDENGINE_HAIKU_DESKTOP_SMOKE") == "1")
            {
                DesktopSmokeApp desktop = null;
                host.Run(app => desktop = new DesktopSmokeApp(app));
                return desktop?.Passed == true ? 0 : 1;
            }
            host.Run(app => smoke ? new SmokeApp(app) : new HelloApp(app));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}

// Draws ordinary engine geometry and a font atlas, then exits without manual input.
internal sealed class SmokeApp(AppHostServices services) : Application(services)
{
    private Font font;
    private int draws;

    protected override void OnInitialize()
    {
        RunWhenInactive = true;
        font = Fonts.Create(32);
    }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        if (draws < 240) return;
        Console.WriteLine($"Haiku managed smoke: rendered {draws} frames");
        RequestExit();
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(25, 38, 60));
        graphics.SetColor(new Color(48, 152, 203));
        graphics.FillRect(20, 20, 460, 130);
        graphics.SetFont(font);
        graphics.SetColor(Color.White);
        graphics.DrawString("WindEngine · 中文 日本語 한국어 Ω 😀", 40, 100);
        draws++;
    }

    protected override void OnDispose() => font?.Dispose();
}
