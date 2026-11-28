using WindEngine.Platforms.Web;

BrowserApplication.Run("wind.hello", services => new HelloApp(services, services.Graphics.RenderDevice.RenderEffectBackend, 0),
    new BrowserHostOptions { LogicalWidth = 960, LogicalHeight = 540 });
