using WindEngine;
using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.Fonts;
using WindEngine.Graphics.Drawing;

namespace Hello.Haiku;

// Opt-in interactive test of the production SystemInteraction and notification services.
internal sealed class DesktopSmokeApp : Application
{
    private readonly AppHostServices services;
    internal DesktopSmokeApp(AppHostServices services) : base(services) => this.services = services;
    private Font font;
    private string step = "Preparing Haiku desktop smoke";
    internal bool Passed { get; private set; }

    protected override void OnInitialize()
    {
        RunWhenInactive = true;
        font = Fonts.Create(26);
        _ = VerifyAsync();
    }

    private async Task VerifyAsync()
    {
        try
        {
            Say("1: Open a UTF-8 file containing WindEngine File Panel");
            PickedFile chosen = await services.Interaction.PickFileAsync();
            if (chosen == null) throw new InvalidOperationException("The first open was canceled.");
            using (var reader = new StreamReader(chosen.Content))
                if (!chosen.Name.Contains("测试", StringComparison.Ordinal)
                    || (await reader.ReadToEndAsync()).Trim() != "WindEngine File Panel")
                    throw new InvalidOperationException("Incorrect selected filename or content.");
            Say("2: Cancel the next Open dialog");
            if (await services.Interaction.PickFileAsync() != null)
                throw new InvalidOperationException("The second open must cancel.");
            Say("3: Save the UTF-8 filename in the QA disk");
            using (MemoryStream payload = new("skipWindEngine Save Panel"u8.ToArray()))
            {
                payload.Position = 4;
                if (!await services.Interaction.SaveFileAsync("保存-test.txt", payload) || !payload.CanRead)
                    throw new InvalidOperationException("Save failed, canceled, or disposed its source.");
            }
            Say("4: Scheduling a visible notification");
            if (!await services.Notifications.RequestPermissionAsync()
                || !await services.Notifications.ReplaceAsync([new LocalNotification("desktop-smoke",
                    DateTimeOffset.UtcNow.AddSeconds(1), "WindEngine Haiku", "Native notification smoke")]))
                throw new InvalidOperationException("The Haiku notification service is unavailable.");
            await Task.Delay(3500, services.Loop.Lifetime);
            Passed = true;
            Say("Haiku desktop smoke PASS");
        }
        catch (Exception error) { Console.Error.WriteLine(error); }
        finally { RequestExit(); }
    }

    private void Say(string message)
    {
        step = message;
        Console.WriteLine(message);
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(25, 38, 60));
        graphics.SetFont(font);
        graphics.SetColor(Color.White);
        graphics.DrawString(step, 24, 60);
    }

    protected override void OnDispose() => font?.Dispose();
}
