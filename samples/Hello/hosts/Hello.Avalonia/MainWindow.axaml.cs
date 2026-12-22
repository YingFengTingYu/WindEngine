using Avalonia.Controls;
using Avalonia.Interactivity;
using WindEngine.Graphics.OpenGL;

namespace Hello.Avalonia;

public partial class MainWindow : Window
{
    public MainWindow() : this(false) { }

    internal MainWindow(bool smoke)
    {
        InitializeComponent();
        if (smoke)
        {
            ShowActivated = ShowInTaskbar = false;
            Opacity = 0;
            GameView.Stopped += (_, _) => Dispatcher.Post(Close);
            global::Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                throw new TimeoutException("No game frames. Check Avalonia OpenGL interop."), TimeSpan.FromSeconds(15));
        }
        GameView.Started += (_, _) =>
        {
            PauseButton.IsEnabled = ResetButton.IsEnabled = true;
            if (!smoke) GameView.Focus();
        };
        GameView.Start(services =>
        {
            var backend = services.Graphics is OpenGLESGraphicsDriver ? "OpenGL ES" : "OpenGL";
            Backend.Text = $"Avalonia  /  {backend}";
            Console.WriteLine(Backend.Text);
            return new KiteGame(services, smoke);
        });
    }

    private void TogglePause(object? sender, RoutedEventArgs args)
    {
        if (GameView.IsPaused) GameView.Resume();
        else GameView.Pause();
        PauseButton.Content = GameView.IsPaused ? "Resume" : "Pause";
        ResetButton.IsEnabled = !GameView.IsPaused;
        if (!GameView.IsPaused) GameView.Focus();
    }

    private async void Reset(object? sender, RoutedEventArgs args)
    {
        if (!GameView.IsRunning) return;
        try
        {
            await GameView.InvokeAsync(game => ((KiteGame)game).Reset());
            GameView.Focus();
        }
        catch (OperationCanceledException) { /* The view was detached before the next frame. */ }
    }
}
