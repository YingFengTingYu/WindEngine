using WindEngine.App;
using WindEngine.Graphics.Drawing;
using System.Net.Sockets;
using WindEngine;
using WindEngine.Platforms.Linux;
using WindEngine.UI.Containers;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;
using WindEngine.UI.Layout;

internal static class LinuxAccessibilitySmoke
{
    internal static void Run(LinuxWindowSystem system) => new LinuxHost(new LinuxWindowOptions
    {
        Title = "WindEngine accessibility smoke", ApplicationId = "wind-accessibility-smoke",
        Width = 320, Height = 200, WindowSystem = system, EnableAudio = false, EnableMicrophone = false
    }).Run(services => new TestApp(services));

    internal static void RunSpeech(int port)
    {
        using var client = new TcpClient();
        client.Connect("127.0.0.1", port);
        using var speech = new SpeechDispatcherVoice(client.GetStream());
        if (speech.Voices.Count != 1 || speech.Voices[0].Id != "Test Voice")
            throw new InvalidOperationException("Speech voice catalog did not round-trip.");
        speech.Speak("中文\n.leading dot", interrupt: false);
        if (!SpinWait.SpinUntil(() => !speech.IsSpeaking, TimeSpan.FromSeconds(4)))
            throw new InvalidOperationException("Speech END notification not applied.");
        speech.Speak("cancel this", interrupt: false);
        speech.Stop();
        if (speech.IsSpeaking) throw new InvalidOperationException("Speech cancellation not applied.");
        Console.WriteLine("PASS: private Speech Dispatcher peer, escaped UTF-8, completion and cancellation.");
    }

    private sealed class TestApp(AppHostServices services) : Application(services)
    {
        protected override void OnInitialize()
        {
            RunWhenInactive = true;
            var panel = new UiStackPanelNode { Orientation = UiOrientation.Vertical };
            panel.Add(new UiButtonNode { AccessibleName = "启动测试", Layout = new() { Width = 150, Height = 50 },
                Activated = _ => { Console.WriteLine("activated"); RequestExit(); } });
            panel.Add(new UiTextInputNode { AccessibleName = "密文", Layout = new() { Width = 150, Height = 45 },
                PasswordChar = '*', Text = "do-not-disclose" });
            UI.AddRoot(new UiRoot(panel) { UpdateWithManager = true });
            Console.WriteLine("accessible-app-ready");
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(21, 67, 131));
    }
}
