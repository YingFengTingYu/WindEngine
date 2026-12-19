#if NETSTANDARD2_1
using System.Globalization;
#else
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#endif
using WindEngine;
using WindEngine.App;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.Haiku;
using WindEngine.Samples;

namespace Hello.Haiku;

public static class Entry
{
    private enum Mode { Hello, Smoke, DesktopSmoke }

#if NETSTANDARD2_1
    public static int Main(string[] args)
    {
        if (args.Length is not (2 or 3) || args[0] != "--haiku-host-services" ||
            (args.Length == 3 && args[2] is not ("--smoke" or "--desktop-smoke")) ||
            !ulong.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong address) ||
            address == 0 || (IntPtr.Size == 4 && address > uint.MaxValue))
        {
            Console.Error.WriteLine("Launch with windengine-haiku --mono /path/to/mono /path/to/Hello.Haiku.dll [--smoke|--desktop-smoke].");
            return 2;
        }
        Mode mode = args.Length == 2 ? Mode.Hello : args[2] == "--smoke" ? Mode.Smoke : Mode.DesktopSmoke;
        return Launch(unchecked((nint)(nuint)address), mode);
    }
#else
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int Run(nint services) => Launch(services, Mode.Hello);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int RunSmoke(nint services) => Launch(services, Mode.Smoke);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static int RunDesktopSmoke(nint services) => Launch(services, Mode.DesktopSmoke);
#endif

    private static int Launch(nint services, Mode mode)
    {
        try
        {
            var host = new HaikuHost(services, new()
            {
                Title = WindEngine.Generated.AppInfo.Title, ApplicationId = WindEngine.Generated.AppInfo.Id, Width = 960, Height = 540
            });
            if (mode == Mode.DesktopSmoke)
            {
                DesktopSmokeApp desktop = null;
                host.Run(app => desktop = new DesktopSmokeApp(app));
                return desktop?.Passed == true ? 0 : 1;
            }
            host.Run(app => mode == Mode.Smoke ? new SmokeApp(app) : new HelloApp(app));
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
