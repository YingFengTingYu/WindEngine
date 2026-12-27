using WindEngine.App;
using WindEngine.Graphics.Rendering;
#nullable enable
using System;
using Bootsharp;
using WindEngine;
using WindEngine.Platforms.BilibiliToy;

// Compiled into the entry assembly so Bootsharp can generate its browser exports.
public static partial class BilibiliToyApplication
{
    private static Func<AppHostServices, Application> createApp = null!;
    private static BrowserHostOptions options = new();
    private static string settingsKey = string.Empty;

    public static void Run(string gameId, Func<AppHostServices, Application> factory, BrowserHostOptions? hostOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentNullException.ThrowIfNull(factory);
        if (createApp != null) throw new InvalidOperationException("Browser entry point is already registered.");
        settingsKey = gameId;
        createApp = factory;
        options = hostOptions ?? new BrowserHostOptions();
    }

    /// <summary>Use after Run has registered the application, from the factory or a player action.</summary>
    [Import] public static partial IToyBridge GetToyBridge();
    [Import] public static partial IBrowserBridge GetBridge();
    [Import] public static partial string GetSystemLanguage();
    [Import] public static partial int GetDeviceMemoryMiB();
    [Import] public static partial bool AllocateMultisampleTexture(bool gpu, int id, int width, int height);
    [Export] public static string GetSettingsKey() => settingsKey;
    [Export] public static string GetGraphicsBackend() => options.GraphicsBackend switch
    {
        GraphicsBackend.Auto => "auto",
        GraphicsBackend.WebGL => "webgl",
        GraphicsBackend.WebGPU => "webgpu",
        _ => throw new NotSupportedException($"Unsupported browser graphics backend {options.GraphicsBackend}.")
    };
    [Export] public static bool UsesPresentationPolicy(IBrowserSession session) =>
        session is BrowserHost host && host.Application.Presentation.Status.Revision > 0;
    [Export] public static bool IsGravityEnabled() => options.EnableGravity;
    // Bootsharp does not export default interface members on the browser session.
    [Export] public static bool HitTestFocusedTextInput(IBrowserSession session, double x, double y) => session.HitTestFocusedTextInput(x, y);
    [Export] public static void UpdateTextInputOcclusion(IBrowserSession session, int height) => session.UpdateTextInputOcclusion(height);
    [Export] public static void UpdateSurfaceMetrics(IBrowserSession session, int width, int height,
        float left, float top, float right, float bottom) => session.UpdateSurfaceMetrics(width, height, left, top, right, bottom);
    [Export] public static IBrowserSession Create(string backend, int width, int height) =>
        new BrowserHost(GetBridge(), createApp, options with
        {
            Width = width,
            Height = height,
            SystemLanguageProvider = options.SystemLanguageProvider ?? GetSystemLanguage,
            GraphicsBackend = backend switch
            {
                "auto" => GraphicsBackend.Auto,
                "webgl" => GraphicsBackend.WebGL,
                "webgpu" => GraphicsBackend.WebGPU,
                _ => throw new NotSupportedException($"Unsupported browser graphics backend {backend}.")
            }
        }, BrowserGraphicsDrivers.CreateDefault(AllocateMultisampleTexture, GetDeviceMemoryMiB));
}
