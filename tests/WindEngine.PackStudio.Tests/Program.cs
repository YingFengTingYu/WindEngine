using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using WindEngine.PackStudio;

AppBuilder.Configure<StudioApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
{
    UseHeadlessDrawing = false
}).SetupWithoutStarting();
var window = new StudioWindow();
window.Show();
Dispatcher.UIThread.RunJobs();
var list = window.FindControl<ListBox>("AssetList")!;
if (list.ItemCount != 4 || window.FindControl<Image>("Preview")!.Source == null)
{
    throw new Exception("Example preview did not load.");
}

if (args.Length > 0)
{
    using var frame = window.CaptureRenderedFrame();
    frame!.Save(args[0]);
}
var search = window.FindControl<TextBox>("Search")!;
search.Text = "Greetings";
Dispatcher.UIThread.RunJobs();
if (list.ItemCount != 1 || window.FindControl<TextBlock>("AssetTitle")!.Text != "island:Greetings")
{
    throw new Exception("Search did not select the matching public target.");
}

window.Close();
Console.WriteLine("PASS Studio preview and filtering");
PackRoundTrip.Run();
