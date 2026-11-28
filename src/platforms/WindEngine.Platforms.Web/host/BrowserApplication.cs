#nullable enable
using System;
using Bootsharp;
using WindEngine;
using WindEngine.Platforms.Web;

// Compiled into the entry assembly so Bootsharp can generate its browser exports.
public static partial class BrowserApplication
{
    private static Func<AppHostServices, App> createApp = null!;
    private static BrowserHostOptions options = new();
    private static string settingsKey = string.Empty;

    public static void Run(string gameId, Func<AppHostServices, App> factory, BrowserHostOptions? hostOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentNullException.ThrowIfNull(factory);
        settingsKey = gameId;
        createApp = factory;
        options = hostOptions ?? new BrowserHostOptions();
    }

    [Import] public static partial IBrowserBridge GetBridge();
    [Export] public static string GetSettingsKey() => settingsKey;
    [Export] public static IBrowserSession Create(string backend, int width, int height) =>
        new BrowserHost(GetBridge(), createApp, options with
        {
            Width = width,
            Height = height,
            GraphicsBackend = backend == "webgpu" ? GraphicsBackend.WebGPU : GraphicsBackend.WebGL
        });
}
