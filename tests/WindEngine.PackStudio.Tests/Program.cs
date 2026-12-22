using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    frame!.Save(args[0], PngBitmapEncoderOptions.Default);
}
static void Click(Button button)
{
    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
}

Click(window.FindControl<Button>("ManageAtlases")!);
var atlasDialog = window.OwnedWindows.Single();
var controls = atlasDialog.GetVisualDescendants().ToArray();
controls.OfType<TextBox>().Single(t => t.PlaceholderText == "图集 ID").Text = "Crystals";
controls.OfType<CheckBox>().Single(c => c.Content?.ToString()?.Contains("island:Crystal") == true).IsChecked = true;
Dispatcher.UIThread.RunJobs();
if (args.Length > 0)
{
    using var frame = atlasDialog.CaptureRenderedFrame();
    frame!.Save(Path.ChangeExtension(args[0], "atlas.png"), PngBitmapEncoderOptions.Default);
}
Click(controls.OfType<Button>().Single(b => b.Content?.ToString() == "应用"));
if (!window.FindControl<TextBlock>("Details")!.Text!.Contains("图集 Crystals"))
    throw new Exception("Atlas assignment did not reach the inspector.");
Click(window.FindControl<Button>("ManageAtlases")!);
atlasDialog = window.OwnedWindows.Single();
controls = atlasDialog.GetVisualDescendants().ToArray();
controls.OfType<CheckBox>().Single(c => c.Content?.ToString()?.Contains("island:Crystal") == true).IsChecked = false;
Click(controls.OfType<Button>().Single(b => b.Content?.ToString() == "应用"));
if (window.FindControl<TextBlock>("Details")!.Text!.Contains("图集"))
    throw new Exception("Dissolving the atlas did not restore standalone images.");
Click(window.FindControl<Button>("AssetSettings")!);
var settings = window.OwnedWindows.Single();
Click(settings.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "取消"));
Console.WriteLine("PASS Studio create and dissolve an atlas, inspect image properties");

var search = window.FindControl<TextBox>("Search")!;
search.Text = "Greetings";
Dispatcher.UIThread.RunJobs();
if (list.ItemCount != 1 || window.FindControl<TextBlock>("AssetTitle")!.Text != "island:Greetings")
{
    throw new Exception("Search did not select the matching public target.");
}

window.Close();
Dispatcher.UIThread.RunJobs();
var discard = window.OwnedWindows.Single();
Click(discard.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "放弃更改"));
Console.WriteLine("PASS Studio preview and filtering");
PackRoundTrip.Run();
