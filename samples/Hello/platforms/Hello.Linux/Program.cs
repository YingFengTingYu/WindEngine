using WindEngine.Platforms.Linux;
using WindEngine.Samples;

new LinuxHost(new LinuxWindowOptions
    {
        Title = "WindEngine Hello", ApplicationId = "windengine.hello",
        WindowSystem = args.Contains("--wayland") ? LinuxWindowSystem.Wayland : LinuxWindowSystem.X11
    })
    .Run(services => new HelloApp(services));
