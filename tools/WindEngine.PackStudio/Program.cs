using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace WindEngine.PackStudio
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args) => AppBuilder.Configure<StudioApp>()
            .UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    public sealed class StudioApp : Application
    {
        public override void Initialize() => AvaloniaXamlLoader.Load(this);

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new StudioWindow();
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
